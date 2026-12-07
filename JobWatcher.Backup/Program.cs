using JobWatcher.Backup;
using JobWatcher.Backup.Core;
using JobWatcher.Backup.Sources;

// Usage:
//   dotnet run -- run        daily check for every feed: post new / reopened / reposted listings
//   dotnet run -- digest     weekly summary post for every feed
//   dotnet run -- selftest   offline tests of the tracking logic
//   dotnet run -- aitest     check the Gemini connection
//
// Environment variables:
//   DISCORD_WEBHOOK_URL          #backup-jobs webhook
//   DISCORD_WEBHOOK_DEV          #dev-jobs webhook          (feed is skipped until set)
//   DISCORD_WEBHOOK_INTERNSHIPS  #internships webhook       (feed is skipped until set)
//   DISCORD_WEBHOOK_SEEK         #seek webhook              (feed is skipped until set)
//   SEEK_API_URL                 base URL of a running omkarcloud/seek-scraper (SEEK source is skipped until set)
//   GEMINI_API_KEY / GEMINI_MODEL   AI relevance check (falls back to keyword rules)
//   ADZUNA_APP_ID / ADZUNA_APP_KEY  Adzuna API (optional source)
//   JOOBLE_API_KEY                  Jooble API (optional source)
//   STATE_PATH            path of backup-jobs.json; other feeds' memory files live in the same folder
//   DRY_RUN               "true" = print instead of posting, and don't save state (also runs feeds without webhooks)

var mode = args.FirstOrDefault()?.ToLowerInvariant() ?? "run";
if (mode == "selftest") return SelfTest.Run();
if (mode == "aitest") return await AiDiagnostics.RunAsync();

var statePath = Env("STATE_PATH") ?? "state/backup-jobs.json";
var stateDir = Path.GetDirectoryName(Path.GetFullPath(statePath))!;
var dryRun = string.Equals(Env("DRY_RUN"), "true", StringComparison.OrdinalIgnoreCase);
var now = DateTimeOffset.UtcNow;
var sydney = TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");

using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; JobWatcher/1.0; personal job alerts)");
http.DefaultRequestHeaders.Accept.ParseAdd("application/json, application/rss+xml, */*");
using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(25));

var runners = Config.Feeds()
    .Select(f => (Feed: f, Runner: new FeedRunner(f, http, dryRun, stateDir, sydney)))
    .Where(x => { if (!x.Runner.Enabled) Console.WriteLine($"[{x.Feed.Key}] skipped: {x.Feed.WebhookEnv} not set"); return x.Runner.Enabled; })
    .ToList();

if (mode == "digest")
{
    foreach (var (_, runner) in runners) await runner.DigestAsync(now, cts.Token);
    return 0;
}

// Fetch each source once, only if an enabled feed uses it.
var needed = runners.SelectMany(x => x.Feed.SourceNames).ToHashSet();
var results = new Dictionary<string, SourceResult>();
foreach (var source in Config.Sources().Where(s => needed.Contains(s.Name)))
{
    try
    {
        var listings = await source.FetchAsync(http, cts.Token);
        results[source.Name] = new SourceResult(source.Name, true, listings);
        Console.WriteLine($"{source.Name}: {listings.Count} listings");
    }
    catch (SourceNotConfiguredException ex)
    {
        results[source.Name] = new SourceResult(source.Name, false, [], SourceStatus.NotConfigured);
        Console.WriteLine($"{source.Name}: skipped ({ex.Message})");
    }
    catch (Exception ex) when (ex is not OperationCanceledException || !cts.IsCancellationRequested)
    {
        results[source.Name] = new SourceResult(source.Name, false, [], ex.Message);
        Console.WriteLine($"{source.Name}: FAILED - {ex.Message}");
    }
}

// One feed failing must not stop the others.
var exitCode = 0;
foreach (var (feed, runner) in runners)
{
    try { await runner.RunAsync(results, now, cts.Token); }
    catch (Exception ex) { Console.WriteLine($"[{feed.Key}] FAILED: {ex}"); exitCode = 1; }
}
return exitCode;

static string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;

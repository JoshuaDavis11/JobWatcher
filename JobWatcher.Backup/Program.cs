using System.Text.Json.Nodes;
using JobWatcher.Backup;
using JobWatcher.Backup.Core;
using JobWatcher.Backup.Sources;

// Usage:
//   dotnet run -- run        daily check: post new / reopened / reposted listings
//   dotnet run -- digest     weekly summary post
//   dotnet run -- selftest   offline tests of the tracking logic
//
// Environment variables:
//   DISCORD_WEBHOOK_URL   Discord channel webhook (if missing, messages are printed instead)
//   GEMINI_API_KEY        Google AI Studio key for the AI relevance check (optional; falls back to keyword rules)
//   GEMINI_MODEL          default "gemini-flash-lite-latest"
//   STATE_PATH            default "state/backup-jobs.json"
//   DRY_RUN               "true" = print instead of posting, and don't save state

var mode = args.FirstOrDefault()?.ToLowerInvariant() ?? "run";
if (mode == "selftest") return SelfTest.Run();
if (mode == "aitest") return await AiDiagnostics.RunAsync();

var statePath = Env("STATE_PATH") ?? "state/backup-jobs.json";
var dryRun = string.Equals(Env("DRY_RUN"), "true", StringComparison.OrdinalIgnoreCase);
var webhook = Env("DISCORD_WEBHOOK_URL");
var now = DateTimeOffset.UtcNow;
var sydney = TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");

using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; JobWatcher-Backup/1.0; personal job alerts)");
http.DefaultRequestHeaders.Accept.ParseAdd("application/json, application/rss+xml, */*");

var discord = new DiscordNotifier(http, webhook, dryRun);
var (state, isNewState) = StateStore.Load(statePath);
using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(15));

if (mode == "digest")
{
    await Digest.PostAsync(state, discord, now, sydney, cts.Token);
    state.LastDigest = now;
    if (!dryRun) StateStore.Save(statePath, state);
    return 0;
}

// ---------------- Daily run ----------------
var sources = Config.Sources();
var results = new List<SourceResult>();
foreach (var source in sources)
{
    try
    {
        var listings = await source.FetchAsync(http, cts.Token);
        results.Add(new SourceResult(source.Name, true, listings));
        Console.WriteLine($"{source.Name}: {listings.Count} listings");
    }
    catch (Exception ex)
    {
        results.Add(new SourceResult(source.Name, false, [], ex.Message));
        Console.WriteLine($"{source.Name}: FAILED - {ex.Message}");
    }
}

// Track per-source health so a broken site is reported instead of silently returning nothing.
var healthAlerts = new List<string>();
foreach (var r in results)
{
    if (!state.Sources.TryGetValue(r.Source, out var h)) state.Sources[r.Source] = h = new SourceHealth();
    if (r.Success)
    {
        if (h.FailureAlertSent) healthAlerts.Add($"✅ **{r.Source}** is working again.");
        h.LastSuccess = now; h.ConsecutiveFailures = 0; h.FailureAlertSent = false;
    }
    else
    {
        h.LastFailure = now; h.LastError = r.Error; h.ConsecutiveFailures++;
        if (h.ConsecutiveFailures >= 3 && !h.FailureAlertSent)
        {
            healthAlerts.Add($"⚠️ **{r.Source}** has failed {h.ConsecutiveFailures} runs in a row: `{DiscordNotifier.Truncate(r.Error ?? "", 150)}`. " +
                             "Check that site manually until it's fixed.");
            h.FailureAlertSent = true;
        }
    }
}

// 0. If the relevance rules changed since the saved decisions, re-check every open listing once.
//    Listings that only now match get posted (as "now matches your filters"); ones that stop matching drop out quietly.
var previouslyRelevant = new Dictionary<string, bool>();
var reclassifying = !isNewState && state.ClassifierVersion != GeminiClassifier.ProfileVersion;
if (reclassifying)
{
    Console.WriteLine($"Relevance rules changed (v{state.ClassifierVersion} -> v{GeminiClassifier.ProfileVersion}); re-checking open listings.");
    foreach (var t in state.Jobs.Values)
    {
        previouslyRelevant[t.Listing.Key] = t.Relevant == true;
        if (t.Status == JobStatus.Open) t.Relevant = null;
        else (t.Relevant, t.RelevanceReason) = Filters.StrictRule(t.Listing) is var r && Filters.InSydneyArea(t.Listing) ? (r.Relevant, r.Reason) : (false, "outside Sydney area");
    }
}
state.ClassifierVersion = GeminiClassifier.ProfileVersion;

// 1. Record what we saw; get listings that still need a relevance decision.
var unclassified = Tracker.RecordSightings(state, results, now);

// 2. Cheap filters first: wrong location or obviously unrelated => irrelevant without asking the AI.
var candidates = new List<JobListing>();
foreach (var l in unclassified)
{
    var t = state.Jobs[l.Key];
    if (!Filters.InSydneyArea(l)) { t.Relevant = false; t.RelevanceReason = "outside Sydney area"; }
    else if (!Filters.LooksPossiblyRelevant(l)) { t.Relevant = false; t.RelevanceReason = "no matching role words"; }
    else candidates.Add(l);
}

// 3. AI check on the remaining candidates (falls back to keyword rules if unavailable).
var aiNote = "";
if (candidates.Count > 0)
{
    Dictionary<string, (bool Relevant, string Reason)> decisions = new();
    var apiKey = Env("GEMINI_API_KEY");
    Console.WriteLine($"Candidates needing a relevance decision: {candidates.Count}");
    if (!string.IsNullOrWhiteSpace(apiKey))
    {
        // Separate client: AI calls can legitimately take longer than the 60s used for job sites.
        using var aiHttp = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        var errors = new List<string>();
        try
        {
            decisions = await new GeminiClassifier(aiHttp, apiKey, Env("GEMINI_MODEL") ?? "gemini-flash-lite-latest")
                .ClassifyAsync(candidates, errors, cts.Token);
        }
        catch (Exception ex) { errors.Add(ex.Message); }

        Console.WriteLine($"AI decided {decisions.Count}/{candidates.Count}" +
                          (errors.Count > 0 ? $"; {errors.Count} batch(es) failed: {errors[0]}" : ""));
        if (decisions.Count < candidates.Count)
            aiNote = decisions.Count == 0
                ? "AI check unavailable this run; used keyword rules."
                : $"AI check partly failed; {candidates.Count - decisions.Count} listing(s) used keyword rules.";
    }
    foreach (var l in candidates)
    {
        var (relevant, reason) = decisions.TryGetValue(l.Key, out var d) ? d : Filters.StrictRule(l);
        if (relevant && Filters.HardExclude(l) is { Excluded: true } hx) (relevant, reason) = (false, hx.Reason);
        state.Jobs[l.Key].Relevant = relevant;
        state.Jobs[l.Key].RelevanceReason = reason;
    }
}

// 4. Diff against memory.
var (changes, newlyClosed) = Tracker.Apply(state, results, now, firstRun: isNewState);

// Listings that were already open but only match after a rules change.
var nowMatching = reclassifying
    ? state.Jobs.Values.Where(t => t.Status == JobStatus.Open && t.Relevant == true && t.FirstSeen != now &&
                                   previouslyRelevant.TryGetValue(t.Listing.Key, out var was) && !was).ToList()
    : [];
foreach (var t in nowMatching) { t.LastChange = ChangeKind.New; t.LastChangeAt = now; }
var droppedCount = reclassifying
    ? state.Jobs.Values.Count(t => t.Relevant == false && previouslyRelevant.TryGetValue(t.Listing.Key, out var was) && was)
    : 0;

// 5. Post to Discord.
var embeds = new List<JsonObject>();
foreach (var c in changes.OrderBy(c => c.Kind))
{
    var (heading, colour, extra) = c.Kind switch
    {
        ChangeKind.New => ("🆕", DiscordNotifier.Green, (string?)null),
        ChangeKind.Reopened => ("🔁 Reopened:", DiscordNotifier.Orange, "Was closed, now open again."),
        _ => ("🔁 Reposted:", DiscordNotifier.Purple,
            c.RepostOf is { } o ? $"Similar to *{o.Listing.Title}* first seen {ToLocal(o.FirstSeen, sydney):d MMM yyyy}." : null)
    };
    embeds.Add(DiscordNotifier.JobEmbed(c.Job, heading, colour, extra));
}

if (isNewState)
{
    var open = state.Jobs.Values.Where(j => j.Relevant == true && j.Status == JobStatus.Open)
        .OrderBy(j => j.Listing.Source).ToList();
    await discord.PostAsync(
        $"👋 **Backup Job Watcher is set up.** First scan found **{open.Count}** relevant listing(s) open right now. " +
        "From now on you'll only get posts for new, reopened or reposted roles, plus a summary every Sunday.",
        open.Select(j => DiscordNotifier.JobEmbed(j, "📌", DiscordNotifier.Blue)).ToList(), cts.Token);
}
else if (embeds.Count > 0)
{
    await discord.PostAsync($"**{embeds.Count}** new backup-career listing(s)" + (aiNote.Length > 0 ? $" · _{aiNote}_" : ""),
        embeds, cts.Token);
}

if (reclassifying && (nowMatching.Count > 0 || droppedCount > 0))
{
    await discord.PostAsync(
        $"🔧 **Filters updated.** Re-checked everything that's open: {droppedCount} listing(s) no longer match and were dropped" +
        (nowMatching.Count > 0 ? $", {nowMatching.Count} now match:" : "."),
        nowMatching.Select(t => DiscordNotifier.JobEmbed(t, "🆕", DiscordNotifier.Green, "Already open; matches your updated filters.")).ToList(),
        cts.Token);
}

if (healthAlerts.Count > 0)
    await discord.PostAsync(null, [DiscordNotifier.TextEmbed("Source status", string.Join("\n", healthAlerts), DiscordNotifier.Red)], cts.Token);

Console.WriteLine($"Changes: {changes.Count}, newly closed: {newlyClosed.Count}, tracked: {state.Jobs.Count}");
state.LastRun = now;
if (!dryRun) StateStore.Save(statePath, state);
return 0;

static string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;
static DateTimeOffset ToLocal(DateTimeOffset d, TimeZoneInfo tz) => TimeZoneInfo.ConvertTime(d, tz);

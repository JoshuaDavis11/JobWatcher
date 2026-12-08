using static JobWatcher.Backup.Tests.TestData;

namespace JobWatcher.Backup.Tests;

/// <summary>
/// FeedRunner's re-check after a rules change (ProfileVersion bump). Runs offline: a temp state folder, no webhook,
/// no GEMINI_API_KEY, and an HttpClient whose FixtureHandler has no routes, so any HTTP call fails the test.
/// </summary>
[Collection(EnvironmentTests.Name)] // clears GEMINI_API_KEY and captures Console output
public sealed class FeedRunnerTests : IDisposable
{
    private const string StateFile = "dev-jobs.json";
    private const string WebhookEnv = "JOBWATCHER_TEST_WEBHOOK_NEVER_SET";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "jobwatcher-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string? _savedGeminiKey = Environment.GetEnvironmentVariable("GEMINI_API_KEY");
    private readonly FixtureHandler _http = new(); // no routes: every request throws
    private readonly DevRules _rules = new(internships: false);

    // Read from the rules so these tests don't need editing at every ProfileVersion bump.
    private static readonly int Current = new DevRules(internships: false).ProfileVersion;
    private static readonly int Old = Current - 1;

    public FeedRunnerTests()
    {
        Directory.CreateDirectory(_dir);
        Environment.SetEnvironmentVariable("GEMINI_API_KEY", null);
        Environment.SetEnvironmentVariable(WebhookEnv, null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("GEMINI_API_KEY", _savedGeminiKey);
        Directory.Delete(_dir, recursive: true);
    }

    private static readonly JobListing Electrical = Listing("Graduate Electrical Engineer") with { Id = "electrical" };
    private static readonly JobListing Software = Listing("Graduate Software Developer") with { Id = "software" };
    private static readonly JobListing ClosedGeneric = Listing("Mainfreight Graduate Program") with { Id = "closed" };

    private static TrackedJob Tracked(JobListing l, JobStatus status = JobStatus.Open) => new()
    {
        Listing = l, Status = status, FirstSeen = Day0, LastSeen = Day0,
        ClosedAt = status == JobStatus.Closed ? Day0.AddDays(1) : null,
        Relevant = true, RelevanceReason = "title: Graduate",
    };

    /// <summary>Saves a previous-version state, runs the feed once (its only source fails, so nothing is fetched), returns output.</summary>
    private async Task<string> RunWithOldState(bool dryRun, int? savedVersion = null)
    {
        var state = new WatcherState { ClassifierVersion = savedVersion ?? Old, LastRun = Day0.AddDays(1) };
        foreach (var t in new[] { Tracked(Electrical), Tracked(Software), Tracked(ClosedGeneric, JobStatus.Closed) })
            state.Jobs[t.Listing.Key] = t;
        StateStore.Save(Path.Combine(_dir, StateFile), state);

        var feed = new FeedDefinition("dev", "Dev Jobs", WebhookEnv, StateFile, ["X"], _rules);
        var runner = new FeedRunner(feed, _http.Client(), dryRun, _dir, TimeZoneInfo.Utc);
        var results = new Dictionary<string, SourceResult> { ["X"] = new("X", false, [], "HTTP 500") };

        var original = Console.Out;
        var output = new StringWriter();
        Console.SetOut(output);
        try { await runner.RunAsync(results, Day0.AddDays(2), CancellationToken.None); }
        finally { Console.SetOut(original); }

        Assert.Empty(_http.Requests); // no live HTTP (no webhook, no AI)
        return output.ToString();
    }

    private WatcherState Saved() => StateStore.Load(Path.Combine(_dir, StateFile)).State;

    [Fact]
    public async Task DryRun_NewlyExcludedOpenListingIsReportedAsDropped()
    {
        var output = await RunWithOldState(dryRun: true);

        Assert.Contains($"rules changed (v{Old} -> v{Current})", output);
        Assert.Contains("dropped: Graduate Electrical Engineer (Co) - rule: non-software role", output);
        Assert.Contains("Filters updated.", output);
        Assert.DoesNotContain("dropped: Graduate Software Developer", output);
        // Closed listings are re-scored by Fallback but not listed as dropped: the post is about what's open.
        Assert.DoesNotContain("dropped: Mainfreight Graduate Program", output);
    }

    [Fact]
    public async Task DryRun_DoesNotSaveState()
    {
        await RunWithOldState(dryRun: true);
        Assert.Equal(Old, Saved().ClassifierVersion);
    }

    [Fact]
    public async Task NewlyExcludedOpenListingSavedAsNotRelevant()
    {
        // dryRun=false with no webhook set: Discord posts are printed, not sent, and the state is saved.
        await RunWithOldState(dryRun: false);
        var job = Saved().Jobs[Electrical.Key];

        Assert.Equal(JobStatus.Open, job.Status);
        Assert.False(job.Relevant);
        Assert.StartsWith("rule: ", job.RelevanceReason);
        Assert.Equal(Current, Saved().ClassifierVersion);
    }

    [Fact]
    public async Task StillValidOpenListingWaitsForNextSighting()
    {
        await RunWithOldState(dryRun: false);
        Assert.Null(Saved().Jobs[Software.Key].Relevant); // re-checked when next fetched, not dropped
    }

    [Fact]
    public async Task ClosedListingRescoredWithFallback()
    {
        await RunWithOldState(dryRun: false);
        var job = Saved().Jobs[ClosedGeneric.Key];
        Assert.False(job.Relevant);
        Assert.StartsWith("keyword rule:", job.RelevanceReason);
    }

    [Fact]
    public async Task SameVersionDoesNotRecheck()
    {
        var output = await RunWithOldState(dryRun: false, savedVersion: _rules.ProfileVersion);

        Assert.DoesNotContain("rules changed", output);
        Assert.DoesNotContain("Filters updated", output);
        Assert.True(Saved().Jobs[Electrical.Key].Relevant);
    }
}

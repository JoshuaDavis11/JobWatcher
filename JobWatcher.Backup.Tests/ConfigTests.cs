using static JobWatcher.Backup.Tests.TestData;

namespace JobWatcher.Backup.Tests;

/// <summary>Which feeds and sources run, and that paused ones stay out of the weekly summary.</summary>
[Collection(EnvironmentTests.Name)] // captures Console output
public sealed class ConfigTests
{
    [Fact]
    public void OnlyCoreEmployersRun()
    {
        Assert.Equal(["backup", "dev", "internships"], Config.Feeds().Select(f => f.Key));
        Assert.Equal(["ANZ", "CommBank", "EnergyAustralia", "TfNSW", "TfNSW Dev", "Transgrid", "Westpac"],
            Config.Feeds().SelectMany(f => f.SourceNames).Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void EveryFeedSourceExists() // a typo would silently watch nothing
    {
        var known = Config.Sources().Select(s => s.Name).ToHashSet();
        Assert.All(Config.AllFeeds().SelectMany(f => f.SourceNames), n => Assert.Contains(n, known));
    }

    [Fact]
    public async Task DigestLeavesOutPausedSources()
    {
        var state = new WatcherState();
        foreach (var (source, title) in new[] { ("Active", "Graduate Developer"), ("Paused", "Junior Developer") })
        {
            var l = Listing(title) with { Source = source, Id = source };
            state.Jobs[l.Key] = new TrackedJob
            { Listing = l, FirstSeen = Day0, LastSeen = Day0, Status = JobStatus.Open, Relevant = true };
            state.Sources[source] = new SourceHealth { ConsecutiveFailures = 4 };
        }
        var original = Console.Out;
        var output = new StringWriter();
        Console.SetOut(output);
        try
        {
            using var http = new HttpClient(new FixtureHandler()); // no routes: any request throws
            await Digest.PostAsync(state, new DiscordNotifier(http, null, true, "Test"), "Test", ["Active"], Day0,
                TimeZoneInfo.Utc, CancellationToken.None);
        }
        finally { Console.SetOut(original); }

        var text = output.ToString();
        Assert.Contains("Graduate Developer", text);
        Assert.Contains("**Active**", text);
        Assert.DoesNotContain("Junior Developer", text);
        Assert.DoesNotContain("**Paused**", text);
    }
}

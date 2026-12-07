namespace JobWatcher.Backup.Tests;

/// <summary>Shared builders for the tracker tests.</summary>
internal static class TestData
{
    public static readonly DateTimeOffset Day0 = new(2027, 3, 1, 0, 0, 0, TimeSpan.Zero);

    public static JobListing Job(string id, string title, string company = "Amazon Web Services") =>
        new("AWS", id, title, company, "Sydney, New South Wales, AUS", $"https://example/{id}");

    public static JobListing Listing(string title, string location = "Sydney", string summary = "") =>
        new("X", "1", title, "Co", location, "u", Summary: summary);

    public static SourceResult Ok(params JobListing[] jobs) => new("AWS", true, jobs);

    /// <summary>One run on day <paramref name="day"/>, treating every listing as relevant.</summary>
    public static List<JobChange> Step(WatcherState s, SourceResult r, int day, bool firstRun = false)
    {
        var now = Day0.AddDays(day);
        foreach (var l in Tracker.RecordSightings(s, [r], now))
            s.Jobs[l.Key].Relevant = true;
        return Tracker.Apply(s, [r], now, firstRun).Changes;
    }
}

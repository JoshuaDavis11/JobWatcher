using JobWatcher.Backup.Core;

namespace JobWatcher.Backup;

/// <summary>
/// Quick offline smoke check (`dotnet run -- selftest`), kept so the workflow's selftest mode still works.
/// The full test suite lives in JobWatcher.Backup.Tests (`dotnet test`); add new cases there, not here.
/// </summary>
public static class SelfTest
{
    private static int _failures;

    public static int Run()
    {
        _failures = 0;
        var day0 = new DateTimeOffset(2027, 3, 1, 0, 0, 0, TimeSpan.Zero);
        var job = new JobListing("AWS", "1", "Datacenter IT Technician Trainee (6 months)", "Amazon Web Services", "Sydney, NSW", "https://example/1");
        var state = new WatcherState();

        List<JobChange> Step(int day, bool firstRun, params JobListing[] jobs)
        {
            var r = new SourceResult("AWS", true, jobs);
            foreach (var l in Tracker.RecordSightings(state, [r], day0.AddDays(day))) state.Jobs[l.Key].Relevant = true;
            return Tracker.Apply(state, [r], day0.AddDays(day), firstRun).Changes;
        }

        Step(0, true);
        var c = Step(1, false, job);
        Check(c.Count == 1 && c[0].Kind == ChangeKind.New, "tracker: new listing posted as New");
        Step(2, false); Step(3, false);
        Check(state.Jobs["AWS:1"].Status == JobStatus.Closed, "tracker: two missed runs close a listing");
        c = Step(4, false, job);
        Check(c.Count == 1 && c[0].Kind == ChangeKind.Reopened, "tracker: same id coming back is Reopened");

        Check(Filters.InSydneyArea(job), "filters: Sydney kept");
        Check(Filters.StrictRule(job).Relevant, "filters: DC IT trainee kept");
        Check(new DevRules(internships: false).HardExclude(job with { Title = "Senior Software Engineer" }).Excluded, "dev rules: senior excluded");

        Console.WriteLine(_failures == 0 ? "All self-tests passed." : $"{_failures} self-test(s) FAILED.");
        return _failures == 0 ? 0 : 1;
    }

    private static void Check(bool ok, string name)
    {
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}");
        if (!ok) _failures++;
    }
}

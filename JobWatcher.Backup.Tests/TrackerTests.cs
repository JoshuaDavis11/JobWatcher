using static JobWatcher.Backup.Tests.TestData;

namespace JobWatcher.Backup.Tests;

public class TrackerTests
{
    [Fact]
    public void NewThenClosedThenReopened()
    {
        var s = new WatcherState();
        var trainee = Job("1", "Datacenter IT Technician Trainee (6 months)");
        Step(s, Ok(), 0, firstRun: true);

        var c = Step(s, Ok(trainee), 1);
        Assert.Single(c);
        Assert.Equal(ChangeKind.New, c[0].Kind);

        Assert.Empty(Step(s, Ok(trainee), 2)); // same listing next day is not re-posted

        Step(s, Ok(), 3);
        Assert.Equal(JobStatus.Open, s.Jobs["AWS:1"].Status);   // one missed run does not close
        Step(s, Ok(), 4);
        Assert.Equal(JobStatus.Closed, s.Jobs["AWS:1"].Status); // two missed runs close

        c = Step(s, Ok(trainee), 5);
        Assert.Single(c);
        Assert.Equal(ChangeKind.Reopened, c[0].Kind);
    }

    [Fact]
    public void RepostWithNewIdIsReposted_UnrelatedTitleIsNew()
    {
        var s = new WatcherState();
        Step(s, Ok(), 0, firstRun: true);
        Step(s, Ok(Job("10", "Datacenter IT Technician Trainee (6 months), Data Centre Operations, Sydney")), 1);
        Step(s, Ok(), 2);
        Step(s, Ok(), 3); // closes

        var repost = Job("11", "Data Center IT Technician Trainee (12 months), Data Centre Operations");
        var c = Step(s, Ok(repost), 10);
        Assert.Single(c);
        Assert.Equal(ChangeKind.Reposted, c[0].Kind);
        Assert.Equal("10", c[0].RepostOf?.Listing.Id);

        c = Step(s, Ok(repost, Job("12", "Software Development Engineer")), 11);
        Assert.Single(c);
        Assert.Equal(ChangeKind.New, c[0].Kind);
    }

    [Fact]
    public void FailingSourceNeverClosesListings()
    {
        var s = new WatcherState();
        Step(s, Ok(), 0, firstRun: true);
        Step(s, Ok(Job("20", "Data Centre Technician")), 1);
        var failed = new SourceResult("AWS", false, [], "timeout");
        for (var d = 2; d < 6; d++) Tracker.Apply(s, [failed], Day0.AddDays(d), false);
        Assert.Equal(JobStatus.Open, s.Jobs["AWS:20"].Status);
    }

    [Fact]
    public void FirstRunIsSilent()
    {
        var s = new WatcherState();
        Assert.Empty(Step(s, Ok(Job("30", "Data Centre Technician")), 0, firstRun: true));
    }

    [Fact]
    public void SameJobFromBoardAndAggregatorPostedOnce_BoardWins()
    {
        var s = new WatcherState();
        var board = new JobListing("Greenhouse", "atl-1", "Graduate Software Engineer", "Atlassian", "Sydney", "u1");
        var agg = new JobListing("Adzuna", "99", "Graduate Software Engineer", "Atlassian Pty Ltd", "Sydney, NSW", "u2");
        SourceResult[] results = [new("Greenhouse", true, [board]), new("Adzuna", true, [agg])];
        Tracker.RecordSightings(s, results, Day0);
        foreach (var t in s.Jobs.Values) t.Relevant = true;

        var c = Tracker.Apply(s, results, Day0, false).Changes;
        Assert.Single(c);
        Assert.Equal("Greenhouse", c[0].Job.Listing.Source);
    }

    [Theory]
    [InlineData("Atlassian", "Atlassian Pty Ltd", true)]
    [InlineData("Canva", "Atlassian", false)]
    public void CompanyNamesComparedLoosely(string a, string b, bool same) =>
        Assert.Equal(same, Tracker.SameCompany(a, b));
}

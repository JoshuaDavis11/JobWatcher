using JobWatcher.Backup.Sources;

namespace JobWatcher.Backup.Tests;

/// <summary>Source parsers run against saved JSON in Fixtures/. No live HTTP.</summary>
public class SourceParsingTests
{
    [Fact]
    public async Task AmazonJobs_ParsesListings_SkipsMissingIds()
    {
        var handler = new FixtureHandler().Route("amazon.jobs/en/search.json", "amazon-search.json");
        using var http = handler.Client();

        var jobs = await new AmazonJobsSource(["datacenter"]).FetchAsync(http, CancellationToken.None);

        Assert.Equal(2, jobs.Count);
        var trainee = Assert.Single(jobs, j => j.Id == "2876543");
        Assert.Equal("AWS", trainee.Source);
        Assert.Equal("Datacenter IT Technician Trainee (6 months)", trainee.Title);
        Assert.Equal("Sydney, New South Wales, AUS", trainee.Location);
        Assert.Equal("https://www.amazon.jobs/en/jobs/2876543/datacenter-it-technician-trainee", trainee.Url);
        Assert.StartsWith("Employment type: full-time.", trainee.Summary, StringComparison.Ordinal);

        // normalized_location empty -> falls back to location
        Assert.Equal("AU, NSW, Eastern Creek", Assert.Single(jobs, j => j.Id == "2876544").Location);
    }

    [Fact]
    public async Task Workable_ParsesListings_SkipsInternal()
    {
        var handler = new FixtureHandler().Route("apply.workable.com/api/v3/accounts/cdc-data-centres/jobs", "workable-jobs.json");
        using var http = handler.Client();

        var jobs = await new WorkableSource("CDC", "cdc-data-centres", "CDC Data Centres").FetchAsync(http, CancellationToken.None);

        Assert.Equal(["A1B2C3D4E5", "F6G7H8I9J0"], jobs.Select(j => j.Id));
        var first = jobs[0];
        Assert.Equal("Sydney, New South Wales, Australia", first.Location);
        Assert.Equal("https://apply.workable.com/cdc-data-centres/j/A1B2C3D4E5/", first.Url);
        Assert.Equal("Infrastructure, Networks", first.Summary);
        Assert.Equal("Eastern Creek, Australia", jobs[1].Location);
        Assert.Single(handler.Requests); // empty nextPage stops paging
    }

    [Fact]
    public async Task UnknownUrlFailsInsteadOfGoingLive()
    {
        using var http = new FixtureHandler().Client();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AmazonJobsSource(["x"]).FetchAsync(http, CancellationToken.None));
    }
}

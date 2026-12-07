using JobWatcher.Backup.Sources;

namespace JobWatcher.Backup.Tests;

/// <summary>SeekSource against a saved seek-scraper /jobs/search response. No live HTTP.</summary>
[Collection(EnvironmentTests.Name)] // sets SEEK_API_URL, so don't run alongside other env-dependent tests
public sealed class SeekSourceTests : IDisposable
{
    private const string BaseUrl = "http://seek.test";

    public SeekSourceTests() => Environment.SetEnvironmentVariable("SEEK_API_URL", BaseUrl + "/");

    public void Dispose() => Environment.SetEnvironmentVariable("SEEK_API_URL", null);

    private static async Task<(IReadOnlyList<JobListing> Jobs, FixtureHandler Handler)> Fetch(params SeekSearch[] searches)
    {
        var handler = new FixtureHandler().Route(BaseUrl + "/jobs/search", "seek-search.json");
        using var http = handler.Client();
        var jobs = await new SeekSource("SEEK", searches).FetchAsync(http, CancellationToken.None);
        return (jobs, handler);
    }

    [Fact]
    public async Task ParsesCards_SkipsMissingIds()
    {
        var (jobs, _) = await Fetch(new SeekSearch("junior software developer", "All Sydney NSW"));

        Assert.Equal(["90000001", "90000002", "90000003", "90000004"], jobs.Select(j => j.Id));
        var junior = jobs[0];
        Assert.Equal("SEEK", junior.Source);
        Assert.Equal("Junior Software Developer", junior.Title);
        Assert.Equal("Acme Software", junior.Company);
        Assert.Equal("Parramatta, Sydney NSW", junior.Location);
        Assert.Equal("https://www.seek.com.au/job/90000001", junior.Url);
        Assert.Equal(new DateTimeOffset(2027, 2, 20, 1, 0, 0, TimeSpan.Zero), junior.PostedAt);
        Assert.Equal("Employment type: Full time. Join our .NET team building internal tools. Mentoring from senior devs Hybrid, Parramatta office", junior.Summary);
    }

    [Fact]
    public async Task RemoteAdsAreMarkedRemoteAustralia()
    {
        var (jobs, _) = await Fetch(new SeekSearch("graduate software engineer", RemoteOnly: true));
        var remote = jobs.Single(j => j.Id == "90000002");
        Assert.Equal("Remote - Australia", remote.Location);
        Assert.EndsWith("Listed location: Melbourne VIC.", remote.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingLinkFallsBackToSeekUrl()
    {
        var (jobs, _) = await Fetch(new SeekSearch("associate software engineer"));
        var associate = jobs.Single(j => j.Id == "90000003");
        Assert.Equal("https://www.seek.com.au/job/90000003", associate.Url);
        Assert.Null(associate.PostedAt);
    }

    [Fact]
    public async Task BuildsQueryWithLocationAndRemoteFilters()
    {
        var (_, handler) = await Fetch(new SeekSearch("junior developer", "All Sydney NSW"), new SeekSearch("junior developer", RemoteOnly: true));

        Assert.Equal(2, handler.Requests.Count);
        var sydney = handler.Requests[0].RequestUri!.AbsoluteUri;
        Assert.StartsWith(BaseUrl + "/jobs/search?query=junior%20developer", sydney, StringComparison.Ordinal);
        Assert.Contains("location=All%20Sydney%20NSW", sydney, StringComparison.Ordinal);
        Assert.DoesNotContain("work_arrangement", sydney, StringComparison.Ordinal);
        Assert.Contains("work_arrangement=remote", handler.Requests[1].RequestUri!.AbsoluteUri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CardWithNoWorkTypeDoesNotBreakTheSource()
    {
        var (jobs, _) = await Fetch(new SeekSearch("junior developer"));
        var card = jobs.Single(j => j.Id == "90000004");
        Assert.DoesNotContain("Employment type", card.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ContractAdIsHardExcludedByDevRules()
    {
        var (jobs, _) = await Fetch(new SeekSearch("associate software engineer"));
        var contract = jobs.Single(j => j.Id == "90000003");
        Assert.StartsWith("Employment type: Contract/Temp.", contract.Summary, StringComparison.Ordinal);
        Assert.True(new DevRules(internships: false).HardExclude(contract).Excluded);
    }

    [Fact]
    public async Task RemoteAdForAnotherStateIsStillDropped()
    {
        var (jobs, _) = await Fetch(new SeekSearch("junior developer", RemoteOnly: true));
        var brisbane = jobs.Single(j => j.Id == "90000004");
        Assert.Equal("Remote - Australia", brisbane.Location);
        Assert.Equal(LocationVerdict.No, new DevRules(internships: false).Location(brisbane));
    }

    [Fact]
    public async Task SkippedWhenApiUrlNotSet()
    {
        Environment.SetEnvironmentVariable("SEEK_API_URL", null);
        using var http = new FixtureHandler().Client();
        await Assert.ThrowsAsync<SourceNotConfiguredException>(() =>
            new SeekSource("SEEK", [new SeekSearch("x")]).FetchAsync(http, CancellationToken.None));
    }

    // The SEEK feed reuses DevRules, so check SEEK-shaped listings go the right way through them.
    [Theory]
    [InlineData("Parramatta, Sydney NSW", LocationVerdict.Yes)]
    [InlineData("Remote - Australia", LocationVerdict.Unknown)] // AI checks it's open to Australians
    [InlineData("Melbourne VIC", LocationVerdict.No)]
    public void SeekLocationsWorkWithDevRules(string location, LocationVerdict expected) =>
        Assert.Equal(expected, new DevRules(internships: false).Location(TestData.Listing("Junior Software Developer", location)));

    [Theory]
    [InlineData("Associate Software Engineer")]
    [InlineData("Entry Level Software Developer")]
    [InlineData("Trainee Software Developer")]
    public void BeginnerTitlesAreCandidates(string title) =>
        Assert.True(new DevRules(internships: false).PossiblyRelevant(TestData.Listing(title)));
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EnvironmentTests
{
    public const string Name = "Environment variables";
}

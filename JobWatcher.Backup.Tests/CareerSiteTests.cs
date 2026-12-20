using System.Net;
using JobWatcher.Backup.Sources;

namespace JobWatcher.Backup.Tests;

public sealed class CareerSiteTests
{
    private const string Host = "careers.example.test";

    /// <summary>Serves the fixtures; job 1003 is gone (404) and anything else fails the test.</summary>
    private sealed class Site : HttpMessageHandler
    {
        public List<string> Opened { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Opened.Add(url);
            if (url.Contains("/1003/", StringComparison.Ordinal)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            var file = url.EndsWith("/sitemap.xml", StringComparison.Ordinal) ? "successfactors-sitemap.xml"
                : url.Contains("/1001/", StringComparison.Ordinal) ? "successfactors-graduate.html"
                : url.Contains("/1002/", StringComparison.Ordinal) ? "successfactors-trainee.html"
                : throw new InvalidOperationException($"Should not have opened {url}");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", file))) });
        }
    }

    private static async Task<(IReadOnlyList<JobListing> Jobs, Site Site)> Fetch()
    {
        var site = new Site();
        using var http = new HttpClient(site);
        var jobs = await new SuccessFactorsSource("Test", Host, "Parent Co", "Sydney Trains").FetchAsync(http, CancellationToken.None);
        return (jobs, site);
    }

    [Fact]
    public async Task SuccessFactors_OpensOnlyPossibleFits_NeverServices()
    {
        var (jobs, site) = await Fetch();
        Assert.Equal(["1001", "1002"], jobs.Select(j => j.Id)); // 1003 is gone; that isn't a failure
        Assert.Equal(4, site.Opened.Count); // sitemap + 1001, 1002, 1003
        Assert.All(site.Opened, u => Assert.DoesNotContain("/services/", u)); // robots.txt disallows it
    }

    [Fact]
    public async Task SuccessFactors_ReadsJobPage()
    {
        var job = (await Fetch()).Jobs[0];
        Assert.Equal("Expression of Interest - 2028 AU Graduate Program", job.Title);
        Assert.Equal("Parent Co", job.Company);
        Assert.Equal("Mel, Sydney, Perth, AU", job.Location);
        Assert.Equal("Streams include Technology & Data.", job.Summary); // nothing from "similar jobs"
        Assert.Equal(new DateTimeOffset(2027, 3, 1, 13, 0, 0, TimeSpan.Zero), job.ClosesAt);
        // "Syd" must not make the dev feed treat it as a Perth job.
        Assert.Equal(LocationVerdict.Yes, new DevRules(internships: false).Location(job));
    }

    [Fact]
    public async Task SuccessFactors_ReadsAddressPartsSubsidiaryAndContractType()
    {
        var job = (await Fetch()).Jobs[1];
        Assert.Equal("Telecommunications Trainee & Apprentice", job.Title);
        Assert.Equal("Sydney Trains", job.Company);
        Assert.Equal("Sydney, NSW, AU, 2000", job.Location);
        Assert.NotNull(DevRules.NotPermanentReason(job));
    }

    [Fact]
    public async Task Oracle_KeepsAustralianJobs_ShowsEverySite()
    {
        using var http = new FixtureHandler().Route("recruitingCEJobRequisitions", "oracle-jobs.json").Client();
        var job = Assert.Single(await new OracleSource("Westpac", "bank.test", "CX", "Westpac", "https://bank.test/job/", ["graduate"])
            .FetchAsync(http, CancellationToken.None));
        Assert.Equal("Melbourne, VIC, Australia / Sydney, NSW, Australia", job.Location);
        Assert.Equal("https://bank.test/job/1", job.Url);
        Assert.Equal("Westpac", job.Company);
    }
}

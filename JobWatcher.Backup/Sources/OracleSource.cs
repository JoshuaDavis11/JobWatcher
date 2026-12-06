using JobWatcher.Backup.Core;

namespace JobWatcher.Backup.Sources;

/// <summary>
/// Oracle careers (Oracle HCM recruiting REST API used by careers.oracle.com).
/// Oracle's keyword search is very loose, so we search location words and
/// keep only Australian results.
/// </summary>
public sealed class OracleSource(IEnumerable<string> queries) : IJobSource
{
    private const string Api = "https://eeho.fa.us2.oraclecloud.com/hcmRestApi/resources/latest/recruitingCEJobRequisitions";

    public string Name => "Oracle";

    public async Task<IReadOnlyList<JobListing>> FetchAsync(HttpClient http, CancellationToken ct)
    {
        var results = new Dictionary<string, JobListing>();
        foreach (var q in queries)
        {
            var finder = $"findReqs;siteNumber=CX_45001,keyword=\"{q}\",limit=100,sortBy=POSTING_DATES_DESC";
            var url = $"{Api}?onlyData=true&expand=requisitionList.secondaryLocations&finder={Uri.EscapeDataString(finder)}";
            var json = await SourceHelpers.GetJsonAsync(http, url, ct);
            var reqs = json?["items"]?[0]?["requisitionList"]?.AsArray() ?? [];
            foreach (var r in reqs)
            {
                if (SourceHelpers.Str(r?["PrimaryLocationCountry"]) != "AU") continue;
                var id = SourceHelpers.Str(r?["Id"]);
                if (id.Length == 0 || results.ContainsKey(id)) continue;
                results[id] = new JobListing(
                    Source: Name,
                    Id: id,
                    Title: SourceHelpers.Str(r?["Title"]),
                    Company: "Oracle",
                    Location: SourceHelpers.Str(r?["PrimaryLocation"]),
                    Url: $"https://careers.oracle.com/en/sites/jobsearch/job/{id}",
                    PostedAt: SourceHelpers.Date(r?["PostedDate"]),
                    Summary: SourceHelpers.StripHtml(SourceHelpers.Str(r?["ShortDescriptionStr"])));
            }
            await SourceHelpers.Pause(ct);
        }
        return results.Values.ToList();
    }
}

using JobWatcher.Backup.Core;

namespace JobWatcher.Backup.Sources;

/// <summary>
/// Oracle HCM recruiting REST API: Oracle's own careers site and Westpac's.
/// Its keyword search is very loose, so only Australian results are kept.
/// </summary>
/// <param name="jobUrl">Public job page address; the job id is added to the end.</param>
public sealed class OracleSource(string name, string host, string siteNumber, string companyName, string jobUrl,
    IEnumerable<string> queries) : IJobSource
{
    private const string SiteName = "Name"; // JSON field

    public string Name => name;

    public async Task<IReadOnlyList<JobListing>> FetchAsync(HttpClient http, CancellationToken ct)
    {
        var results = new Dictionary<string, JobListing>();
        foreach (var q in queries)
        {
            var finder = $"findReqs;siteNumber={siteNumber},keyword=\"{q}\",limit=100,sortBy=POSTING_DATES_DESC";
            var url = $"https://{host}/hcmRestApi/resources/latest/recruitingCEJobRequisitions?onlyData=true&expand=requisitionList.secondaryLocations&finder={Uri.EscapeDataString(finder)}";
            var json = await SourceHelpers.GetJsonAsync(http, url, ct);
            var reqs = json?["items"]?[0]?["requisitionList"]?.AsArray() ?? [];
            foreach (var r in reqs)
            {
                if (SourceHelpers.Str(r?["PrimaryLocationCountry"]) != "AU") continue;
                var id = SourceHelpers.Str(r?["Id"]);
                if (id.Length == 0 || results.ContainsKey(id)) continue;
                // Multi-site jobs list their other sites separately; a Sydney one must not be hidden.
                var places = new[] { SourceHelpers.Str(r?["PrimaryLocation"]) }
                    .Concat((r?["secondaryLocations"]?.AsArray() ?? []).Select(l => SourceHelpers.Str(l?[SiteName])))
                    .Where(s => s.Length > 0).Distinct();
                results[id] = new JobListing(
                    Source: Name,
                    Id: id,
                    Title: SourceHelpers.Str(r?["Title"]),
                    Company: companyName,
                    Location: string.Join(" / ", places),
                    Url: jobUrl + id,
                    PostedAt: SourceHelpers.Date(r?["PostedDate"]),
                    Summary: SourceHelpers.StripHtml(SourceHelpers.Str(r?["ShortDescriptionStr"])));
            }
            await SourceHelpers.Pause(ct);
        }
        return results.Values.ToList();
    }
}

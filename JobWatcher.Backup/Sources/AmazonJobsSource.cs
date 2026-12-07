using JobWatcher.Backup.Core;

namespace JobWatcher.Backup.Sources;

/// <summary>
/// amazon.jobs public search JSON (the same endpoint the website uses).
/// Runs several broad queries because AWS words titles inconsistently
/// ("Datacenter" vs "Data Center" vs "Data Centre").
/// </summary>
public sealed class AmazonJobsSource(IEnumerable<string> queries, string name = "AWS") : IJobSource
{
    public string Name => name;

    public async Task<IReadOnlyList<JobListing>> FetchAsync(HttpClient http, CancellationToken ct)
    {
        var results = new Dictionary<string, JobListing>();
        foreach (var q in queries)
        {
            for (var offset = 0; offset < 200; offset += 50)
            {
                var url = "https://www.amazon.jobs/en/search.json" +
                          $"?base_query={Uri.EscapeDataString(q)}" +
                          "&loc_query=Sydney%2C%20New%20South%20Wales%2C%20Australia&country=AUS" +
                          $"&result_limit=50&offset={offset}&sort=recent";
                var json = await SourceHelpers.GetJsonAsync(http, url, ct);
                var jobs = json?["jobs"]?.AsArray() ?? [];
                foreach (var j in jobs)
                {
                    var id = SourceHelpers.Str(j?["id_icims"]);
                    if (id.Length == 0 || results.ContainsKey(id)) continue;
                    results[id] = new JobListing(
                        Source: Name,
                        Id: id,
                        Title: SourceHelpers.Str(j?["title"]),
                        Company: "Amazon Web Services",
                        Location: SourceHelpers.Str(j?["normalized_location"]) is { Length: > 0 } nl ? nl : SourceHelpers.Str(j?["location"]),
                        Url: "https://www.amazon.jobs" + SourceHelpers.Str(j?["job_path"]),
                        PostedAt: SourceHelpers.Date(j?["posted_date"]),
                        Summary: SourceHelpers.WithEmploymentType(SourceHelpers.Str(j?["job_schedule_type"]),
                                 SourceHelpers.Evidence(SourceHelpers.Str(j?["description_short"]) + " Basic qualifications: " +
                                                         SourceHelpers.Str(j?["basic_qualifications"]) + " Preferred: " +
                                                         SourceHelpers.Str(j?["preferred_qualifications"]))));
                }
                await SourceHelpers.Pause(ct);
                if (jobs.Count < 50) break;
            }
        }
        return results.Values.ToList();
    }
}

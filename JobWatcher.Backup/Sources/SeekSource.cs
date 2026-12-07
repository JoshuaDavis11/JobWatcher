using System.Text.Json.Nodes;
using JobWatcher.Backup.Core;

namespace JobWatcher.Backup.Sources;

/// <summary>
/// SEEK job search via a locally running omkarcloud/seek-scraper API (the workflow starts it at a pinned commit and
/// sets SEEK_API_URL, e.g. http://localhost:8000). Skipped (not reported as failing) when SEEK_API_URL isn't set.
/// Note: SEEK's terms prohibit automated collection; the owner chose to accept that for low-volume personal alerts,
/// so keep it to one page per search, once a day.
/// </summary>
public sealed class SeekSource(string name, IEnumerable<SeekSearch> searches) : IJobSource
{
    public string Name => name;

    public async Task<IReadOnlyList<JobListing>> FetchAsync(HttpClient http, CancellationToken ct)
    {
        var baseUrl = Environment.GetEnvironmentVariable("SEEK_API_URL");
        if (string.IsNullOrWhiteSpace(baseUrl)) throw new SourceNotConfiguredException("SEEK_API_URL not set");
        baseUrl = baseUrl.TrimEnd('/');

        var results = new Dictionary<string, JobListing>();
        foreach (var search in searches)
        {
            var url = $"{baseUrl}/jobs/search?query={Uri.EscapeDataString(search.Query)}" +
                      "&country=AU&sort=date&date_range=last_30_days&page_size=100" +
                      (search.Location != null ? $"&location={Uri.EscapeDataString(search.Location)}" : "") +
                      (search.RemoteOnly ? "&work_arrangement=remote" : "");
            var json = await SourceHelpers.GetJsonAsync(http, url, ct);
            foreach (var j in json?["jobs"]?.AsArray() ?? [])
            {
                var id = SourceHelpers.Str(j?["id"]);
                if (id.Length == 0 || results.ContainsKey(id)) continue;

                var places = (j?["locations"]?.AsArray() ?? []).Select(l => SourceHelpers.Str(l?["label"])).Where(s => s.Length > 0).ToList();
                var remote = (j?["work_arrangements"]?.AsArray() ?? []).Any(a => SourceHelpers.Str(a?["value"]) == "remote");
                var listed = string.Join(" / ", places);
                // Remote ads are judged as "remote in Australia" (the AI checks it's open to Australians). SEEK's listed city
                // (often another state) goes in the summary, not the location, or the location filter would drop the ad.
                // On-site/hybrid ads keep SEEK's own location so the Sydney filter applies.
                var location = remote ? "Remote - Australia" : listed;

                var bullets = (j?["bullet_points"]?.AsArray() ?? []).Select(SourceHelpers.Str).Where(s => s.Length > 0);
                var text = string.Join(" ", new[] { SourceHelpers.Str(j?["teaser"]) }.Concat(bullets)
                    .Append(remote && listed.Length > 0 ? $"Listed location: {listed}." : "").Where(s => s.Length > 0));
                var workType = j?["work_types"] is JsonArray { Count: > 0 } types ? SourceHelpers.Str(types[0]?["label"]) : "";

                results[id] = new JobListing(
                    Source: Name,
                    Id: id,
                    Title: SourceHelpers.Str(j?["title"]),
                    Company: SourceHelpers.Str(j?["company"]?["name"]),
                    Location: location,
                    Url: SourceHelpers.Str(j?["link"]) is { Length: > 0 } link ? link : $"https://www.seek.com.au/job/{id}",
                    PostedAt: SourceHelpers.Date(j?["listed_at"]),
                    Summary: SourceHelpers.WithEmploymentType(workType, SourceHelpers.StripHtml(text, 900)));
            }
            await SourceHelpers.Pause(ct);
        }
        return results.Values.ToList();
    }
}

/// <summary>One SEEK search: keywords, an optional SEEK location (e.g. "All Sydney NSW"), and whether to ask for remote ads only.</summary>
public sealed record SeekSearch(string Query, string? Location = null, bool RemoteOnly = false);

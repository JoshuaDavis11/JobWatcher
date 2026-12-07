using System.Text.Json.Nodes;
using JobWatcher.Backup.Core;

namespace JobWatcher.Backup.Sources;

/// <summary>Thrown by optional sources when their API key isn't configured: the source is skipped, not reported as failing.</summary>
public sealed class SourceNotConfiguredException(string message) : Exception(message);

/// <summary>
/// Adzuna official API, Australian index (adzuna.com.au). Aggregates company sites, recruiters and smaller boards,
/// which is the main way to reach small/medium employers. Free key: developer.adzuna.com.
/// Free tier is roughly 250 calls/day; each query here is one call per page.
/// </summary>
public sealed class AdzunaSource(string name, IEnumerable<(string What, string? Where)> queries, int pages = 1) : IJobSource
{
    public string Name => name;

    public async Task<IReadOnlyList<JobListing>> FetchAsync(HttpClient http, CancellationToken ct)
    {
        var appId = Environment.GetEnvironmentVariable("ADZUNA_APP_ID");
        var appKey = Environment.GetEnvironmentVariable("ADZUNA_APP_KEY");
        if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(appKey))
            throw new SourceNotConfiguredException("ADZUNA_APP_ID / ADZUNA_APP_KEY not set");

        var results = new Dictionary<string, JobListing>();
        foreach (var (what, where) in queries)
        {
            for (var page = 1; page <= pages; page++)
            {
                var url = $"https://api.adzuna.com/v1/api/jobs/au/search/{page}" +
                          $"?app_id={Uri.EscapeDataString(appId)}&app_key={Uri.EscapeDataString(appKey)}" +
                          $"&results_per_page=50&what={Uri.EscapeDataString(what)}&max_days_old=21&sort_by=date" +
                          (where != null ? $"&where={Uri.EscapeDataString(where)}&distance=60" : "") +
                          "&content-type=application/json";
                var json = await SourceHelpers.GetJsonAsync(http, url, ct);
                var items = json?["results"]?.AsArray() ?? [];
                foreach (var j in items)
                {
                    var id = SourceHelpers.Str(j?["id"]);
                    if (id.Length == 0 || results.ContainsKey(id)) continue;
                    results[id] = new JobListing(
                        Source: Name,
                        Id: id,
                        Title: SourceHelpers.StripHtml(SourceHelpers.Str(j?["title"]), 200),
                        Company: SourceHelpers.Str(j?["company"]?["display_name"]),
                        Location: SourceHelpers.Str(j?["location"]?["display_name"]),
                        Url: SourceHelpers.Str(j?["redirect_url"]),
                        PostedAt: SourceHelpers.Date(j?["created"]),
                        Summary: SourceHelpers.StripHtml(SourceHelpers.Str(j?["description"]), 500));
                }
                await SourceHelpers.Pause(ct);
                if (items.Count < 50) break;
            }
        }
        return results.Values.ToList();
    }
}

/// <summary>
/// Jooble official REST API (Australian index). Optional extra coverage. Free key on request: jooble.org/api/about.
/// Uses few calls per run because free keys may have a total request cap.
/// </summary>
public sealed class JoobleSource(string name, IEnumerable<string> keywordSets) : IJobSource
{
    public string Name => name;

    public async Task<IReadOnlyList<JobListing>> FetchAsync(HttpClient http, CancellationToken ct)
    {
        var key = Environment.GetEnvironmentVariable("JOOBLE_API_KEY");
        if (string.IsNullOrWhiteSpace(key)) throw new SourceNotConfiguredException("JOOBLE_API_KEY not set");

        var results = new Dictionary<string, JobListing>();
        foreach (var keywords in keywordSets)
        {
            var body = new JsonObject { ["keywords"] = keywords, ["location"] = "Sydney NSW", ["radius"] = "60", ["page"] = "1" };
            var json = await SourceHelpers.PostJsonAsync(http, $"https://au.jooble.org/api/{key}", body, ct);
            foreach (var j in json?["jobs"]?.AsArray() ?? [])
            {
                var id = SourceHelpers.Str(j?["id"]);
                if (id.Length == 0 || results.ContainsKey(id)) continue;
                results[id] = new JobListing(
                    Source: Name,
                    Id: id,
                    Title: SourceHelpers.StripHtml(SourceHelpers.Str(j?["title"]), 200),
                    Company: SourceHelpers.Str(j?["company"]),
                    Location: SourceHelpers.Str(j?["location"]),
                    Url: SourceHelpers.Str(j?["link"]),
                    PostedAt: SourceHelpers.Date(j?["updated"]),
                    Summary: SourceHelpers.StripHtml(SourceHelpers.Str(j?["snippet"]), 500));
            }
            await SourceHelpers.Pause(ct);
        }
        return results.Values.ToList();
    }
}

/// <summary>
/// Many companies on one public ATS job-board API (Greenhouse, Lever or Ashby). Companies whose board doesn't exist
/// are skipped quietly (logged), so the list can be generous. Only fails if every company fails.
/// </summary>
public sealed class AtsDirectorySource(string name, string ats, IEnumerable<(string Slug, string Company)> companies) : IJobSource
{
    public string Name => name;

    public async Task<IReadOnlyList<JobListing>> FetchAsync(HttpClient http, CancellationToken ct)
    {
        var results = new List<JobListing>();
        int ok = 0, missing = 0, failed = 0;
        string? lastError = null;
        var found = new List<string>();
        foreach (var (slug, company) in companies)
        {
            try
            {
                using var resp = await http.GetAsync(Url(slug), ct);
                if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) { missing++; continue; }
                resp.EnsureSuccessStatusCode();
                var json = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct));
                var parsed = Parse(json, slug, company).ToList();
                results.AddRange(parsed);
                found.Add($"{slug}({parsed.Count})");
                ok++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { failed++; lastError = ex.Message; }
            await Task.Delay(250, ct);
        }
        Console.WriteLine($"  {Name}: {ok} boards ok, {missing} not found, {failed} failed: {string.Join(", ", found)}");
        if (ok == 0 && failed > 0) throw new HttpRequestException($"all {ats} boards failed: {lastError}");
        return results;
    }

    private string Url(string slug) => ats switch
    {
        "greenhouse" => $"https://boards-api.greenhouse.io/v1/boards/{slug}/jobs?content=true",
        "lever" => $"https://api.lever.co/v0/postings/{slug}?mode=json",
        "ashby" => $"https://api.ashbyhq.com/posting-api/job-board/{slug}",
        _ => throw new ArgumentException(ats)
    };

    private IEnumerable<JobListing> Parse(JsonNode? json, string slug, string company)
    {
        switch (ats)
        {
            case "greenhouse":
                foreach (var j in json?["jobs"]?.AsArray() ?? [])
                {
                    var content = System.Net.WebUtility.HtmlDecode(SourceHelpers.Str(j?["content"]));
                    yield return new JobListing(Name, $"{slug}-{SourceHelpers.Str(j?["id"])}", SourceHelpers.Str(j?["title"]), company,
                        SourceHelpers.Str(j?["location"]?["name"]), SourceHelpers.Str(j?["absolute_url"]),
                        SourceHelpers.Date(j?["updated_at"]), Summary: SourceHelpers.Evidence(content));
                }
                break;
            case "lever":
                foreach (var j in json?.AsArray() ?? [])
                {
                    var loc = SourceHelpers.Str(j?["categories"]?["location"]);
                    var workplace = SourceHelpers.Str(j?["workplaceType"]);
                    if (workplace.Equals("remote", StringComparison.OrdinalIgnoreCase)) loc += " (remote)";
                    var created = long.TryParse(SourceHelpers.Str(j?["createdAt"]), out var ms) ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : (DateTimeOffset?)null;
                    var commitment = SourceHelpers.Str(j?["categories"]?["commitment"]);
                    yield return new JobListing(Name, $"{slug}-{SourceHelpers.Str(j?["id"])}", SourceHelpers.Str(j?["text"]), company,
                        loc, SourceHelpers.Str(j?["hostedUrl"]), created,
                        Summary: SourceHelpers.WithEmploymentType(commitment, SourceHelpers.Evidence(SourceHelpers.Str(j?["descriptionPlain"]))));
                }
                break;
            case "ashby":
                foreach (var j in json?["jobs"]?.AsArray() ?? [])
                {
                    var loc = SourceHelpers.Str(j?["location"]);
                    if (SourceHelpers.Str(j?["isRemote"]) == "true") loc += " (remote)";
                    yield return new JobListing(Name, $"{slug}-{SourceHelpers.Str(j?["id"])}", SourceHelpers.Str(j?["title"]), company,
                        loc, SourceHelpers.Str(j?["jobUrl"]), SourceHelpers.Date(j?["publishedAt"]),
                        Summary: SourceHelpers.WithEmploymentType(SourceHelpers.Str(j?["employmentType"]),
                            SourceHelpers.Evidence(SourceHelpers.Str(j?["descriptionPlain"]))));
                }
                break;
        }
    }
}

using System.Text.Json.Nodes;
using JobWatcher.Backup.Core;

namespace JobWatcher.Backup.Sources;

/// <summary>SmartRecruiters public postings API (used by NEXTDC).</summary>
public sealed class SmartRecruitersSource(string name, string companyId, string companyName, string? country = null) : IJobSource
{
    public string Name => name;

    public async Task<IReadOnlyList<JobListing>> FetchAsync(HttpClient http, CancellationToken ct)
    {
        var results = new List<JobListing>();
        for (var offset = 0; offset < 1000; offset += 100)
        {
            var json = await SourceHelpers.GetJsonAsync(http,
                $"https://api.smartrecruiters.com/v1/companies/{companyId}/postings?limit=100&offset={offset}" + (country != null ? $"&country={country}" : ""), ct);
            var content = json?["content"]?.AsArray() ?? [];
            foreach (var p in content)
            {
                var loc = p?["location"];
                var location = string.Join(", ", new[] { SourceHelpers.Str(loc?["city"]), SourceHelpers.Str(loc?["region"]), SourceHelpers.Str(loc?["country"]) }
                    .Where(s => s.Length > 0));
                var id = SourceHelpers.Str(p?["id"]);

                // The list only has title + experience level; fetch the ad text so the AI can tell
                // IT roles from facilities roles with similar titles.
                var summary = SourceHelpers.Str(p?["experienceLevel"]?["label"]);
                var employmentType = SourceHelpers.Str(p?["typeOfEmployment"]?["label"]);
                try
                {
                    var detail = await SourceHelpers.GetJsonAsync(http, $"https://api.smartrecruiters.com/v1/companies/{companyId}/postings/{id}", ct);
                    var sections = detail?["jobAd"]?["sections"];
                    var text = SourceHelpers.Str(sections?["jobDescription"]?["text"]) + " " + SourceHelpers.Str(sections?["qualifications"]?["text"]);
                    if (text.Trim().Length > 0) summary = SourceHelpers.Evidence(text);
                    await SourceHelpers.Pause(ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { /* keep the short summary */ }

                results.Add(new JobListing(
                    Source: Name,
                    Id: id,
                    Title: SourceHelpers.Str(p?["name"]),
                    Company: companyName,
                    Location: location,
                    Url: $"https://jobs.smartrecruiters.com/{companyId}/{id}",
                    PostedAt: SourceHelpers.Date(p?["releasedDate"]),
                    Summary: SourceHelpers.WithEmploymentType(employmentType, summary)));
            }
            await SourceHelpers.Pause(ct);
            if (content.Count < 100) break;
        }
        return results;
    }
}

/// <summary>Workable public jobs API (used by CDC Data Centres and Datacom).</summary>
public sealed class WorkableSource(string name, string accountSlug, string companyName) : IJobSource
{
    public string Name => name;

    public async Task<IReadOnlyList<JobListing>> FetchAsync(HttpClient http, CancellationToken ct)
    {
        var results = new List<JobListing>();
        string? token = null;
        for (var page = 0; page < 30; page++)
        {
            var body = new JsonObject
            {
                ["query"] = "", ["location"] = new JsonArray(), ["department"] = new JsonArray(),
                ["worktype"] = new JsonArray(), ["remote"] = new JsonArray()
            };
            if (token != null) body["token"] = token;

            var json = await SourceHelpers.PostJsonAsync(http, $"https://apply.workable.com/api/v3/accounts/{accountSlug}/jobs", body, ct);
            foreach (var j in json?["results"]?.AsArray() ?? [])
            {
                if (SourceHelpers.Str(j?["isInternal"]) == "true") continue;
                var loc = j?["location"];
                var location = string.Join(", ", new[] { SourceHelpers.Str(loc?["city"]), SourceHelpers.Str(loc?["region"]), SourceHelpers.Str(loc?["country"]) }
                    .Where(s => s.Length > 0));
                var code = SourceHelpers.Str(j?["shortcode"]);
                results.Add(new JobListing(
                    Source: Name,
                    Id: code,
                    Title: SourceHelpers.Str(j?["title"]),
                    Company: companyName,
                    Location: location,
                    Url: $"https://apply.workable.com/{accountSlug}/j/{code}/",
                    PostedAt: SourceHelpers.Date(j?["published"]),
                    Summary: j?["department"] is System.Text.Json.Nodes.JsonArray deps
                        ? string.Join(", ", deps.Select(SourceHelpers.Str))
                        : SourceHelpers.Str(j?["department"])));
            }
            token = SourceHelpers.Str(json?["nextPage"]);
            await SourceHelpers.Pause(ct);
            if (token.Length == 0) break;
        }
        return results;
    }
}

/// <summary>Workday career sites (used by Equinix). Searches with a text query per call.</summary>
public sealed class WorkdaySource(string name, string host, string tenant, string site, string companyName, IEnumerable<string> searches) : IJobSource
{
    public string Name => name;

    public async Task<IReadOnlyList<JobListing>> FetchAsync(HttpClient http, CancellationToken ct)
    {
        var results = new Dictionary<string, JobListing>();
        foreach (var search in searches)
        {
            for (var offset = 0; offset < 200; offset += 20)
            {
                var body = new JsonObject
                {
                    ["appliedFacets"] = new JsonObject(), ["limit"] = 20, ["offset"] = offset, ["searchText"] = search
                };
                var json = await SourceHelpers.PostJsonAsync(http, $"https://{host}/wday/cxs/{tenant}/{site}/jobs", body, ct);
                var postings = json?["jobPostings"]?.AsArray() ?? [];
                foreach (var p in postings)
                {
                    var path = SourceHelpers.Str(p?["externalPath"]);
                    // Requisition id is the trailing "_JR-123456" part of the path.
                    var id = path.Contains('_') ? path[(path.LastIndexOf('_') + 1)..] : path;
                    if (id.Length == 0 || results.ContainsKey(id)) continue;

                    // Multi-site jobs only say "2 Locations" in search results; fetch the job to get the real sites
                    // so a Sydney location isn't hidden.
                    var location = SourceHelpers.Str(p?["locationsText"]);
                    if (System.Text.RegularExpressions.Regex.IsMatch(location, @"^\d+\s+Locations?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    {
                        try
                        {
                            var detail = await SourceHelpers.GetJsonAsync(http, $"https://{host}/wday/cxs/{tenant}/{site}{path}", ct);
                            var info = detail?["jobPostingInfo"];
                            var sites = new List<string> { SourceHelpers.Str(info?["location"]) };
                            sites.AddRange((info?["additionalLocations"]?.AsArray() ?? []).Select(SourceHelpers.Str));
                            var country = SourceHelpers.Str(info?["country"]?["descriptor"]);
                            var joined = string.Join(" / ", sites.Where(x => x.Length > 0));
                            if (joined.Length > 0) location = country.Length > 0 ? $"{joined}, {country}" : joined;
                            await SourceHelpers.Pause(ct);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            // Keep "N Locations"; the location filter lets it through to the AI rather than dropping it.
                        }
                    }

                    results[id] = new JobListing(
                        Source: Name,
                        Id: id,
                        Title: SourceHelpers.Str(p?["title"]),
                        Company: companyName,
                        Location: location,
                        Url: $"https://{host}/{site}{path}",
                        Summary: SourceHelpers.Str(p?["postedOn"]));
                }
                await SourceHelpers.Pause(ct);
                if (postings.Count < 20) break;
            }
        }
        return results.Values.ToList();
    }
}

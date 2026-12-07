using System.Xml.Linq;
using JobWatcher.Backup.Core;

namespace JobWatcher.Backup.Sources;

/// <summary>
/// Transport for NSW / Sydney Trains careers site (SuccessFactors) RSS feed.
/// Catches apprenticeship and traineeship intakes, e.g. the Sydney Trains
/// Telecommunications (OT) apprenticeship.
/// </summary>
public sealed class TransportNswSource(IEnumerable<string> keywords, string name = "TfNSW") : IJobSource
{
    public string Name => name;

    public async Task<IReadOnlyList<JobListing>> FetchAsync(HttpClient http, CancellationToken ct)
    {
        var results = new Dictionary<string, JobListing>();
        foreach (var kw in keywords)
        {
            var url = $"https://jobs.transport.nsw.gov.au/services/rss/job/?locale=en_GB&keywords=({Uri.EscapeDataString(kw)})";
            using var resp = await http.GetAsync(url, ct);
            resp.EnsureSuccessStatusCode();
            var xml = XDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            foreach (var item in xml.Descendants("item"))
            {
                var link = (item.Element("link")?.Value ?? "").Split('?')[0].Trim();
                // Job id is the last path segment: /job/<slug>/<id>/
                var id = link.TrimEnd('/').Split('/').LastOrDefault() ?? "";
                if (id.Length == 0 || results.ContainsKey(id)) continue;

                var rawTitle = item.Element("title")?.Value?.Trim() ?? "";
                // Titles look like "Trainee Driver (Sydney, NSW, AU, 2000)"
                var title = rawTitle;
                var location = "NSW";
                var paren = rawTitle.LastIndexOf(" (", StringComparison.Ordinal);
                if (paren > 0 && rawTitle.EndsWith(')'))
                {
                    title = rawTitle[..paren].Trim();
                    location = rawTitle[(paren + 2)..^1].Trim();
                }

                var description = item.Element("description")?.Value ?? "";
                results[id] = new JobListing(
                    Source: Name,
                    Id: id,
                    Title: title,
                    Company: CompanyFromDescription(description),
                    Location: location,
                    Url: link,
                    PostedAt: SourceHelpers.Date(item.Element("pubDate")?.Value),
                    ClosesAt: ClosingDate(description),
                    Summary: SourceHelpers.StripHtml(description));
            }
            await SourceHelpers.Pause(ct);
        }
        return results.Values.ToList();
    }

    private static string CompanyFromDescription(string description)
    {
        var text = SourceHelpers.StripHtml(description, 2000);
        if (text.Contains("Sydney Trains", StringComparison.OrdinalIgnoreCase)) return "Sydney Trains";
        if (text.Contains("NSW TrainLink", StringComparison.OrdinalIgnoreCase)) return "NSW TrainLink";
        return "Transport for NSW";
    }

    /// <summary>Looks for "Applications close ... 6 July 2025" style text.</summary>
    private static DateTimeOffset? ClosingDate(string description)
    {
        var text = SourceHelpers.StripHtml(description, 5000);
        var m = System.Text.RegularExpressions.Regex.Match(text,
            @"[Aa]pplications?\s+clos\w*[^0-9]{0,40}?(\d{1,2}(?:st|nd|rd|th)?\s+[A-Za-z]+\s+\d{4})");
        if (!m.Success) return null;
        var cleaned = System.Text.RegularExpressions.Regex.Replace(m.Groups[1].Value, @"(?<=\d)(st|nd|rd|th)", "");
        return DateTimeOffset.TryParse(cleaned, System.Globalization.CultureInfo.GetCultureInfo("en-AU"),
            System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null;
    }
}

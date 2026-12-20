using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using JobWatcher.Backup.Core;

namespace JobWatcher.Backup.Sources;

/// <summary>
/// SuccessFactors career sites (Transport for NSW / Sydney Trains, ANZ, EnergyAustralia, Transgrid).
/// Reads the site's sitemap.xml, which lists every open job for bots, then opens only the job pages whose link could
/// be a fit. These sites' robots.txt allows both; it disallows /services/, where their RSS feeds live.
/// </summary>
/// <param name="subsidiaries">Company names to use instead of <paramref name="companyName"/> when the ad mentions one.</param>
public sealed class SuccessFactorsSource(string name, string host, string companyName, params string[] subsidiaries) : IJobSource
{
    // Title words worth opening the ad for. Wide on purpose: the feed rules and AI decide. It only saves page loads.
    private static readonly Regex WorthOpening = new(
        @"grad|junior|\bjnr\b|trainee|apprentic|cadet|intern|vacation|student|placement|clerkship|associate|entry|early career|" +
        @"intake|expression|develop|software|program|engineer|web|stack|mobile|platform|devops|reliability|cloud|automation|test|" +
        @"tech|telecom|network|server|infrastructure|hardware|deployment|data cent|support|desk|\bit\b|\bict\b|\bot\b|signal|" +
        @"digital|cyber|security|system|cabling|fibre|\bnoc\b|\bai\b|machine learning",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Every feed's rules exclude these titles anyway.
    private static readonly Regex Senior = new(
        @"\b(senior|manager|director|head of|principal|architect|vice president)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string[] AddressParts =
        ["streetAddress", "addressLocality", "addressRegion", "addressCountry", "postalCode"];

    private static readonly Regex EmploymentType = new(
        @"data-careersite-propertyid=""customfield\d+""[^>]*>\s*((?:permanent|fixed[\s-]term|temporary|casual|contract|part[\s-]time)[^<]{0,40})<",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public string Name => name;

    public async Task<IReadOnlyList<JobListing>> FetchAsync(HttpClient http, CancellationToken ct)
    {
        var sitemap = XDocument.Parse(await GetAsync(http, $"https://{host}/sitemap.xml", ct) ?? throw new HttpRequestException($"{host} has no sitemap"));
        var results = new Dictionary<string, JobListing>();
        foreach (var link in sitemap.Descendants().Where(e => e.Name.LocalName == "loc").Select(e => e.Value.Trim()))
        {
            // https://<host>/job/<Place-And-Title>/<id>/
            var m = Regex.Match(link, @"/job/(?<slug>[^/]+)/(?<id>\d+)/?$");
            if (!m.Success || results.ContainsKey(m.Groups["id"].Value)) continue;
            if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Host != host) continue;
            var slug = Uri.UnescapeDataString(m.Groups["slug"].Value).Replace('-', ' ');
            if (!WorthOpening.IsMatch(slug) || Senior.IsMatch(slug)) continue;

            await SourceHelpers.Pause(ct);
            if (await GetAsync(http, link, ct) is not { } html) continue; // taken down since the sitemap was made
            results[m.Groups["id"].Value] = Parse(m.Groups["id"].Value, link, html);
        }
        return results.Values.ToList();
    }

    private JobListing Parse(string id, string link, string html)
    {
        var title = Meta(html, "property", "og:title");
        if (title.Length == 0) throw new InvalidOperationException($"No title on {link}: the page layout may have changed");

        // Either one free-text "streetAddress" or separate parts ("Macquarie Park", "NSW", "AU", "2113").
        var place = string.Join(", ", AddressParts
            .Select(p => Meta(html, "itemprop", p)).Where(s => s.Length > 0));
        place = Regex.Replace(place, @"\bSyd\b", "Sydney"); // ANZ: "Mel, Syd, Adel, Brisb, Perth, AU"

        var start = html.IndexOf("itemprop=\"description\"", StringComparison.Ordinal);
        var body = start < 0 ? "" : html[(html.IndexOf('>', start) + 1)..];
        var end = Regex.Match(body, @"<[^<>]*(class=""job-location|id=""similar-jobs|id=""footer)");
        if (end.Success) body = body[..end.Index];
        var text = SourceHelpers.StripHtml(body, 20000);

        return new JobListing(
            Source: Name,
            Id: id,
            Title: title,
            Company: subsidiaries.FirstOrDefault(s => text.Contains(s, StringComparison.OrdinalIgnoreCase)) ?? companyName,
            Location: place,
            Url: link,
            PostedAt: PageDate(Meta(html, "itemprop", "datePosted")),
            ClosesAt: PageDate(Meta(html, "itemprop", "validThrough")),
            Summary: SourceHelpers.WithEmploymentType(
                WebUtility.HtmlDecode(EmploymentType.Match(html).Groups[1].Value), SourceHelpers.Evidence(body)));
    }

    private static string Meta(string html, string attribute, string value) => WebUtility.HtmlDecode(
        Regex.Match(html, $"<meta {attribute}=\"{Regex.Escape(value)}\" content=\"([^\"]*)\"").Groups[1].Value).Trim();

    /// <summary>"Mon Jan 18 13:00:00 UTC 2027"</summary>
    private static DateTimeOffset? PageDate(string s) =>
        DateTimeOffset.TryParseExact(s, "ddd MMM dd HH:mm:ss 'UTC' yyyy", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var d) ? d : null;

    /// <summary>The page, or null if it's gone.</summary>
    private static async Task<string?> GetAsync(HttpClient http, string url, CancellationToken ct)
    {
        using var resp = await http.GetAsync(url, ct);
        if (resp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return null;
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct);
    }
}

using System.Text.Json.Nodes;
using JobWatcher.Backup.Core;

namespace JobWatcher.Backup.Sources;

public interface IJobSource
{
    /// <summary>Short name used in state keys and Discord posts. Never change it once in use.</summary>
    string Name { get; }

    Task<IReadOnlyList<JobListing>> FetchAsync(HttpClient http, CancellationToken ct);
}

internal static class SourceHelpers
{
    public static async Task<JsonNode?> GetJsonAsync(HttpClient http, string url, CancellationToken ct)
    {
        using var resp = await http.GetAsync(url, ct);
        resp.EnsureSuccessStatusCode();
        return JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct));
    }

    public static async Task<JsonNode?> PostJsonAsync(HttpClient http, string url, JsonNode body, CancellationToken ct)
    {
        using var content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
        using var resp = await http.PostAsync(url, content, ct);
        resp.EnsureSuccessStatusCode();
        return JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct));
    }

    public static string Str(JsonNode? node) => node?.ToString()?.Trim() ?? "";

    public static DateTimeOffset? Date(JsonNode? node) => Date(Str(node));

    public static DateTimeOffset? Date(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        return DateTimeOffset.TryParse(s.Trim(), System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null;
    }

    public static string StripHtml(string html, int max = 400)
    {
        var text = System.Text.RegularExpressions.Regex.Replace(html ?? "", "<[^>]+>", " ");
        text = System.Net.WebUtility.HtmlDecode(text);
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
        return text.Length > max ? text[..max] + "…" : text;
    }

    /// <summary>Polite pause between requests to the same site.</summary>
    public static Task Pause(CancellationToken ct) => Task.Delay(400, ct);
}

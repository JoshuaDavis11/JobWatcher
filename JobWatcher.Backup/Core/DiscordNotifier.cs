using System.Text.Json.Nodes;

namespace JobWatcher.Backup.Core;

/// <summary>Posts messages to a Discord channel webhook (embeds, chunked to Discord's limits).</summary>
public sealed class DiscordNotifier(HttpClient http, string? webhookUrl, bool dryRun, string username = "Backup Job Watcher")
{
    private const int MaxEmbedsPerMessage = 10;
    private const int MaxCharsPerMessage = 5500; // Discord limit is 6000 across all embeds

    public static readonly int Green = 0x2ECC71, Orange = 0xE67E22, Blue = 0x3498DB, Red = 0xE74C3C, Grey = 0x95A5A6, Purple = 0x9B59B6;

    public async Task PostAsync(string? content, IReadOnlyList<JsonObject> embeds, CancellationToken ct)
    {
        var batches = new List<List<JsonObject>>();
        var current = new List<JsonObject>();
        var chars = 0;
        foreach (var e in embeds)
        {
            var size = e.ToJsonString().Length;
            if (current.Count == MaxEmbedsPerMessage || (current.Count > 0 && chars + size > MaxCharsPerMessage))
            {
                batches.Add(current); current = []; chars = 0;
            }
            current.Add(e); chars += size;
        }
        if (current.Count > 0 || batches.Count == 0) batches.Add(current);

        for (var i = 0; i < batches.Count; i++)
        {
            var payload = new JsonObject
            {
                ["username"] = username,
                ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() },
                ["embeds"] = new JsonArray(batches[i].Select(e => (JsonNode)e.DeepClone()).ToArray())
            };
            if (i == 0 && !string.IsNullOrWhiteSpace(content)) payload["content"] = content;

            if (dryRun || string.IsNullOrWhiteSpace(webhookUrl))
            {
                Console.WriteLine($"---- [dry run] {username} message ----");
                if (i == 0 && content != null) Console.WriteLine(content);
                foreach (var e in batches[i])
                    Console.WriteLine($"  [{e["title"]}] {e["url"]}\n    {e["description"]?.ToString().Replace("\n", "\n    ")}");
                continue;
            }

            for (var attempt = 0; attempt < 3; attempt++)
            {
                using var body = new StringContent(payload.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
                using var resp = await http.PostAsync(webhookUrl, body, ct);
                if (resp.IsSuccessStatusCode) break;
                if ((int)resp.StatusCode == 429)
                {
                    var wait = resp.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2);
                    await Task.Delay(wait, ct);
                    continue;
                }
                throw new HttpRequestException($"Discord webhook returned {(int)resp.StatusCode}: {await resp.Content.ReadAsStringAsync(ct)}");
            }
            await Task.Delay(700, ct);
        }
    }

    public static JsonObject JobEmbed(TrackedJob job, string heading, int colour, string? extra = null, string? tag = null)
    {
        var l = job.Listing;
        var lines = new List<string> { $"**{l.Company}** · {l.Location}" };
        if (tag != null) lines.Add(tag);
        if (l.PostedAt is { } p) lines.Add($"Posted {p:d MMM yyyy}");
        if (l.ClosesAt is { } c) lines.Add($"⏰ Closes **{c:d MMM yyyy}**");
        if (!string.IsNullOrWhiteSpace(job.RelevanceReason)) lines.Add($"_{job.RelevanceReason}_");
        if (extra != null) lines.Add(extra);

        return new JsonObject
        {
            ["title"] = Truncate($"{heading} {l.Title}", 250),
            ["url"] = l.Url,
            ["description"] = Truncate(string.Join("\n", lines), 1000),
            ["color"] = colour,
            ["footer"] = new JsonObject { ["text"] = l.Source == "Adzuna" ? $"Jobs by Adzuna · id {l.Id}" : $"{l.Source} · id {l.Id}" }
        };
    }

    public static JsonObject TextEmbed(string title, string description, int colour) => new()
    {
        ["title"] = Truncate(title, 250),
        ["description"] = Truncate(description, 4000),
        ["color"] = colour
    };

    public static string Truncate(string s, int n) => s.Length > n ? s[..(n - 1)] + "…" : s;
}

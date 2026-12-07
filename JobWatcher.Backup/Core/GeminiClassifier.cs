using System.Text.Json;
using System.Text.Json.Nodes;

namespace JobWatcher.Backup.Core;

/// <summary>
/// Asks Google Gemini (free tier) which candidate listings are actually a fit.
/// This is what handles odd wording ("DC Ops Associate", "Remote Hands Tech", ...).
/// If the API key is missing or the call fails, callers fall back to Filters.StrictRule.
/// </summary>
public sealed class GeminiClassifier(HttpClient http, string apiKey, string model)
{
    private const string Profile = """
        The candidate is a computing science graduate in Sydney, Australia (graduating mid-2027) with a TAFE
        IT diploma and junior .NET developer experience. These are BACKUP career options for him. He wants
        ENTRY-LEVEL roles he can get without years of specific experience, where the employer trains him:
        - Data centre technician / trainee / operations / remote hands / critical environment technician roles
        - IT hardware / infrastructure technician trainee or junior roles at data centres or cloud providers
        - Apprenticeships or traineeships at Sydney Trains / Transport for NSW, especially Telecommunications,
          Operational Technology (OT), Technology Systems, signals or electrical, and their intake / expression
          of interest postings
        - Graduate programs at data centre operators (software, network or infrastructure streams)
        NOT relevant: senior/lead/manager/principal roles, roles requiring 3+ years' specific experience,
        sales, pure office/admin/finance/HR, construction trades unrelated to the above, roles outside NSW.
        Borderline cases (e.g. "2+ years preferred but not required", mid-level technician roles that say
        training is provided) SHOULD be marked relevant, with the caveat in the reason.
        """;

    /// <summary>
    /// Classifies in small batches. A batch that fails (after one retry) is simply left out of the result,
    /// so only those listings fall back to keyword rules. <paramref name="errors"/> collects the failure messages.
    /// </summary>
    public async Task<Dictionary<string, (bool Relevant, string Reason)>> ClassifyAsync(
        IReadOnlyList<JobListing> jobs, List<string> errors, CancellationToken ct)
    {
        var result = new Dictionary<string, (bool, string)>();
        foreach (var batch in jobs.Chunk(20))
        {
            const int maxAttempts = 4;
            for (var attempt = 1; attempt <= maxAttempts; attempt++)
            {
                try
                {
                    using var perCall = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    perCall.CancelAfter(TimeSpan.FromSeconds(90));
                    foreach (var kv in await ClassifyBatchAsync(batch, perCall.Token)) result[kv.Key] = kv.Value;
                    break;
                }
                catch (RateLimitedException rl) when (!ct.IsCancellationRequested && attempt < maxAttempts)
                {
                    // Free tier is limited per minute: wait as long as Google asks (or 30s), then retry.
                    await Task.Delay(rl.RetryAfter ?? TimeSpan.FromSeconds(30), ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    if (attempt == maxAttempts || ex is RateLimitedException) { errors.Add(Truncate(ex.Message, 200)); break; }
                    await Task.Delay(5000, ct);
                }
            }
            await Task.Delay(5000, ct); // pace requests to stay under free-tier per-minute limits
        }
        return result;
    }

    private async Task<Dictionary<string, (bool, string)>> ClassifyBatchAsync(JobListing[] batch, CancellationToken ct)
    {
        var result = new Dictionary<string, (bool, string)>();
        {
            var items = new JsonArray();
            foreach (var j in batch)
                items.Add(new JsonObject
                {
                    ["key"] = j.Key, ["title"] = j.Title, ["company"] = j.Company,
                    ["location"] = j.Location, ["summary"] = j.Summary.Length > 500 ? j.Summary[..500] : j.Summary
                });

            var prompt = Profile + "\n\nFor each job below decide if it is relevant. Respond ONLY with a JSON array of " +
                         "objects {\"key\": string, \"relevant\": boolean, \"reason\": string (max 15 words)}, one per job.\n\nJobs:\n" +
                         items.ToJsonString();

            var body = new JsonObject
            {
                ["contents"] = new JsonArray(new JsonObject
                {
                    ["parts"] = new JsonArray(new JsonObject { ["text"] = prompt })
                }),
                ["generationConfig"] = new JsonObject
                {
                    ["responseMimeType"] = "application/json",
                    ["temperature"] = 0
                }
            };

            using var req = new HttpRequestMessage(HttpMethod.Post,
                $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent");
            req.Headers.Add("x-goog-api-key", apiKey);
            req.Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json");

            using var resp = await http.SendAsync(req, ct);
            var text = await resp.Content.ReadAsStringAsync(ct);
            if ((int)resp.StatusCode == 429)
            {
                // Body usually includes e.g. "retryDelay": "21s"
                var m = System.Text.RegularExpressions.Regex.Match(text, "\"retryDelay\"\\s*:\\s*\"(\\d+)s\"");
                throw new RateLimitedException(m.Success ? TimeSpan.FromSeconds(int.Parse(m.Groups[1].Value) + 2) : null,
                    $"Gemini rate limit (429): {Truncate(text, 200)}");
            }
            if (!resp.IsSuccessStatusCode)
                throw new HttpRequestException($"Gemini returned {(int)resp.StatusCode}: {Truncate(text, 300)}");

            var answer = JsonNode.Parse(text)?["candidates"]?[0]?["content"]?["parts"]?[0]?["text"]?.ToString()
                         ?? throw new InvalidOperationException("Gemini response had no text");
            answer = answer.Trim().Trim('`');
            if (answer.StartsWith("json", StringComparison.OrdinalIgnoreCase)) answer = answer[4..];

            foreach (var el in JsonDocument.Parse(answer).RootElement.EnumerateArray())
            {
                var key = el.GetProperty("key").GetString();
                if (key == null) continue;
                var relevant = el.TryGetProperty("relevant", out var r) && r.ValueKind == JsonValueKind.True;
                var reason = el.TryGetProperty("reason", out var rs) ? rs.GetString() ?? "" : "";
                result[key] = (relevant, "AI: " + reason);
            }
        }
        return result;
    }

    private static string Truncate(string s, int n) => s.Length > n ? s[..n] + "…" : s;
}

public sealed class RateLimitedException(TimeSpan? retryAfter, string message) : Exception(message)
{
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

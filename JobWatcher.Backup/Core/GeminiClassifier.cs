using System.Text.Json;
using System.Text.Json.Nodes;

namespace JobWatcher.Backup.Core;

/// <summary>
/// Asks Google Gemini (free tier) which candidate listings are actually a fit.
/// This is what handles odd wording ("DC Ops Associate", "Remote Hands Tech", ...).
/// If the API key is missing or the call fails, callers fall back to Filters.StrictRule.
/// </summary>
public sealed class GeminiClassifier(HttpClient http, string apiKey, string model, string profile)
{
    /// <summary>AI instructions for the backup-career feed (version lives in BackupRules.ProfileVersion).</summary>
    public const string BackupProfile = """
        The candidate is a computing science graduate in Sydney, Australia (graduating mid-2027) with a TAFE
        IT diploma and junior .NET developer experience. These are BACKUP career options for him. He wants
        ENTRY-LEVEL or trainee roles on the IT SIDE: setting up and fixing servers, networks and IT equipment,
        including the hands-on physical work.

        RELEVANT (IT side):
        - Data centre IT roles: IT technician / IT operations technician / trainee, remote hands, rack and stack,
          server deployment, hardware break/fix (replacing drives, memory, boards), decommissioning servers
        - Physical network work: network technician, structured cabling, fibre, patching, NOC technician
        - Junior infrastructure roles: junior sysadmin, server or infrastructure technician, field / on-site IT
          technician, desktop or deskside support, IT support or service desk roles where the work is mainly
          hands-on with equipment (on-site, walk-up, deployments)
        - Sydney Trains / Transport for NSW Telecommunications, Operational Technology (OT) or Technology Systems
          apprenticeships and traineeships (radio/comms networks, servers), including intake / expression of
          interest postings for them
        - Graduate programs in network or infrastructure streams

        NOT RELEVANT:
        - FACILITIES roles, even inside data centres and even if they are trainee roles: power, cooling, HVAC,
          generators, UPS, switchgear, chillers, electrical or mechanical maintenance, fire systems, building
          management. Titles like "Engineering Operations", "Technical Operations Engineer", "Critical
          Environment / Critical Facilities Technician", "Facility Operations", "DCEO", "Facilities Technician"
          are facilities roles unless the description is clearly about servers and networks.
        - Phone / call-centre based helpdesk or service desk roles (mainly answering calls or chats)
        - Other trades or apprenticeships: electrical, mechanical, signal fitting/electrician, rail maintenance,
          drivers, construction
        - Physical security / guards, logistics / warehouse, construction, design, commissioning
        - Software developer / software engineer roles (he applies for those separately)
        - Senior / lead / manager / principal roles, or roles needing several years of specific experience with no
          training; sales; office/admin/finance/HR
        - LOCATION: the job must be in Sydney / Greater Sydney within about 1 hour's drive of Voyager Point (south-west
          Sydney, near Liverpool). NOT Wollongong / Illawarra, Central Coast, Newcastle, Blue Mountains beyond ~1 hour,
          regional NSW or other states. National programs or "various locations" that may include Sydney are OK.
        EXPERIENCE: entry-level ads often still ask for "1-2 years", "2+ years" or "1-3 years". The candidate has
        prior professional IT/developer experience, so asks of up to about 3 years ARE relevant; start the reason
        with the ask, e.g. "asks 2+ yrs: ...". Only 4+ years or senior/lead level is NOT relevant.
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
                    ["location"] = j.Location, ["summary"] = j.Summary.Length > 900 ? j.Summary[..900] : j.Summary
                });

            var prompt = profile + "\n\nFor each job below decide if it is relevant. Respond ONLY with a JSON array of " +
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

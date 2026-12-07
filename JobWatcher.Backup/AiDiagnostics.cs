using System.Diagnostics;
using System.Text.Json.Nodes;

namespace JobWatcher.Backup;

/// <summary>`dotnet run -- aitest`: checks the Gemini key, lists available Flash models and times a tiny request.</summary>
public static class AiDiagnostics
{
    public static async Task<int> RunAsync()
    {
        var key = Environment.GetEnvironmentVariable("GEMINI_API_KEY");
        if (string.IsNullOrWhiteSpace(key)) { Console.WriteLine("aitest: GEMINI_API_KEY not set"); return 0; }
        Console.WriteLine($"aitest: key present ({key.Length} chars, starts '{key[..Math.Min(4, key.Length)]}')");
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };

        var models = new List<string>();
        try
        {
            var sw = Stopwatch.StartNew();
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://generativelanguage.googleapis.com/v1beta/models?pageSize=200");
            req.Headers.Add("x-goog-api-key", key);
            using var resp = await http.SendAsync(req);
            var text = await resp.Content.ReadAsStringAsync();
            Console.WriteLine($"aitest: list models -> {(int)resp.StatusCode} in {sw.ElapsedMilliseconds} ms");
            if (!resp.IsSuccessStatusCode) Console.WriteLine("aitest: " + text[..Math.Min(400, text.Length)]);
            foreach (var m in JsonNode.Parse(text)?["models"]?.AsArray() ?? [])
            {
                var name = m?["name"]?.ToString() ?? "";
                var methods = m?["supportedGenerationMethods"]?.ToJsonString() ?? "";
                if (name.Contains("flash") && methods.Contains("generateContent")) models.Add(name.Replace("models/", ""));
            }
            Console.WriteLine("aitest: flash models: " + string.Join(", ", models));
        }
        catch (Exception ex) { Console.WriteLine("aitest: list models failed: " + ex.Message); }

        var toTry = new List<string> { Environment.GetEnvironmentVariable("GEMINI_MODEL") is { Length: > 0 } gm ? gm : "gemini-flash-lite-latest" };
        toTry.AddRange(models.Where(m => m.Contains("lite")).Take(2));
        toTry.AddRange(models.Where(m => !m.Contains("lite") && !m.Contains("preview") && !m.Contains("image") && !m.Contains("tts")).Take(2));
        foreach (var model in toTry.Distinct())
        {
            try
            {
                var sw = Stopwatch.StartNew();
                var body = new JsonObject
                {
                    ["contents"] = new JsonArray(new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = "Reply with the single word OK." }) })
                };
                using var req = new HttpRequestMessage(HttpMethod.Post, $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent");
                req.Headers.Add("x-goog-api-key", key);
                req.Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
                using var resp = await http.SendAsync(req);
                var text = await resp.Content.ReadAsStringAsync();
                Console.WriteLine($"aitest: {model} -> {(int)resp.StatusCode} in {sw.ElapsedMilliseconds} ms: {text.Replace("\n", " ")[..Math.Min(300, text.Length)]}");
            }
            catch (Exception ex) { Console.WriteLine($"aitest: {model} failed: {ex.GetType().Name}: {ex.Message}"); }
        }
        return 0;
    }
}

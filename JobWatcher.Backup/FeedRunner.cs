using System.Text.Json.Nodes;
using JobWatcher.Backup.Core;

namespace JobWatcher.Backup;

/// <summary>Runs one feed (Discord channel): filter, AI check, diff against memory, post.</summary>
public sealed class FeedRunner(FeedDefinition feed, HttpClient http, bool dryRun, string stateDir, TimeZoneInfo tz)
{
    private string StatePath => Path.Combine(stateDir, feed.StateFile);

    private DiscordNotifier Discord() =>
        new(http, Environment.GetEnvironmentVariable(feed.WebhookEnv), dryRun, feed.DisplayName);

    /// <summary>A feed only runs once its webhook is set (or in dry-run mode, which prints instead).</summary>
    public bool Enabled => dryRun || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(feed.WebhookEnv));

    public async Task DigestAsync(DateTimeOffset now, CancellationToken ct)
    {
        var (state, isNew) = StateStore.Load(StatePath);
        if (isNew) { Console.WriteLine($"[{feed.Key}] no memory yet; skipping digest"); return; }
        await Digest.PostAsync(state, Discord(), feed.DisplayName, feed.SourceNames, now, tz, ct);
        state.LastDigest = now;
        if (!dryRun) StateStore.Save(StatePath, state);
    }

    public async Task RunAsync(IReadOnlyDictionary<string, SourceResult> allResults, DateTimeOffset now, CancellationToken ct)
    {
        var rules = feed.Rules;

        // The instant, code-only checks. Returns why a listing is rejected, or null if it needs a relevance decision.
        string? CheapReject(JobListing l) =>
            rules.Location(l) == LocationVerdict.No ? "outside commuting area"
            : !rules.PossiblyRelevant(l) ? "no matching role words"
            : rules.HardExclude(l) is { Excluded: true } hx ? hx.Reason
            : null;
        var discord = Discord();
        var (state, isNewState) = StateStore.Load(StatePath);

        // Sources not configured (missing optional API key) are left out entirely, not treated as failures.
        // Listings the cheap filters reject (location, role words, senior/excluded titles) are dropped here and never
        // stored: those checks are instant to redo every run, and it keeps the memory file small. Only listings that
        // need an AI decision are remembered.
        var results = feed.SourceNames
            .Where(allResults.ContainsKey).Select(n => allResults[n])
            .Where(r => r.Error != SourceStatus.NotConfigured)
            .Select(r => r with
            {
                Listings = r.Listings.Where(l => rules.Location(l) != LocationVerdict.No && rules.PossiblyRelevant(l) &&
                                                 !rules.HardExclude(l).Excluded).ToList()
            })
            .ToList();

        // ---- Per-source health, so a broken site is reported instead of silently returning nothing ----
        var healthAlerts = new List<string>();
        foreach (var r in results)
        {
            if (!state.Sources.TryGetValue(r.Source, out var h)) state.Sources[r.Source] = h = new SourceHealth();
            if (r.Success)
            {
                if (h.FailureAlertSent) healthAlerts.Add($"✅ **{r.Source}** is working again.");
                h.LastSuccess = now; h.ConsecutiveFailures = 0; h.FailureAlertSent = false;
            }
            else
            {
                h.LastFailure = now; h.LastError = r.Error; h.ConsecutiveFailures++;
                if (h.ConsecutiveFailures >= 3 && !h.FailureAlertSent)
                {
                    healthAlerts.Add($"⚠️ **{r.Source}** has failed {h.ConsecutiveFailures} runs in a row: `{DiscordNotifier.Truncate(r.Error ?? "", 150)}`. " +
                                     "Check that site manually until it's fixed.");
                    h.FailureAlertSent = true;
                }
            }
        }

        // ---- Rules changed since the saved decisions? Re-check every open listing once ----
        var previouslyRelevant = new Dictionary<string, bool>();
        var reclassifying = !isNewState && state.ClassifierVersion != rules.ProfileVersion;
        if (reclassifying)
        {
            Console.WriteLine($"[{feed.Key}] rules changed (v{state.ClassifierVersion} -> v{rules.ProfileVersion}); re-checking open listings.");
            foreach (var t in state.Jobs.Values)
            {
                previouslyRelevant[t.Listing.Key] = t.Relevant == true;
                // Open listings: the cheap filters decide now, so newly excluded ones show up as "dropped" even if
                // they aren't fetched again. The rest are re-checked when next seen.
                if (t.Status == JobStatus.Open)
                {
                    var why = CheapReject(t.Listing);
                    t.Relevant = why is null ? null : false;
                    if (why is not null) t.RelevanceReason = why;
                }
                else (t.Relevant, t.RelevanceReason) = rules.Location(t.Listing) != LocationVerdict.No
                    ? rules.Fallback(t.Listing) : (false, "outside commuting area");
            }
        }
        state.ClassifierVersion = rules.ProfileVersion;

        // ---- 1. Record sightings; 2. cheap filters; 3. AI check ----
        var unclassified = Tracker.RecordSightings(state, results, now);
        var candidates = new List<JobListing>();
        foreach (var l in unclassified)
        {
            var t = state.Jobs[l.Key];
            if (CheapReject(l) is { } why) { t.Relevant = false; t.RelevanceReason = why; }
            else candidates.Add(l);
        }

        // Clear-cut cases are decided by code so results don't change from run to run; only the rest go to the AI.
        foreach (var l in candidates.ToList())
        {
            if (rules.Decide(l) is not { } dec) continue;
            // A "yes" still needs the AI when the location is uncertain (e.g. remote: is it open to Australia?).
            if (dec.Relevant && rules.Location(l) != LocationVerdict.Yes) continue;
            state.Jobs[l.Key].Relevant = dec.Relevant;
            state.Jobs[l.Key].RelevanceReason = dec.Reason;
            candidates.Remove(l);
            if (!dec.Relevant) Console.WriteLine($"[{feed.Key}] rejected (experience): {l.Title} ({l.Company}) - {dec.Reason}");
        }

        var aiNote = "";
        if (candidates.Count > 0)
        {
            Console.WriteLine($"[{feed.Key}] candidates needing a relevance decision: {candidates.Count}");
            Dictionary<string, (bool Relevant, string Reason)> decisions = new();
            var apiKey = Environment.GetEnvironmentVariable("GEMINI_API_KEY");
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                using var aiHttp = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
                var errors = new List<string>();
                var model = Environment.GetEnvironmentVariable("GEMINI_MODEL") is { Length: > 0 } m ? m : "gemini-flash-lite-latest";
                try { decisions = await new GeminiClassifier(aiHttp, apiKey, model, rules.Profile).ClassifyAsync(candidates, errors, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException) { errors.Add(ex.Message); }

                Console.WriteLine($"[{feed.Key}] AI decided {decisions.Count}/{candidates.Count}" +
                                  (errors.Count > 0 ? $"; {errors.Count} batch(es) failed: {errors[0]}" : ""));
                if (decisions.Count < candidates.Count)
                    aiNote = decisions.Count == 0
                        ? "AI check unavailable this run; used keyword rules."
                        : $"AI check partly failed; {candidates.Count - decisions.Count} listing(s) used keyword rules.";
            }
            foreach (var l in candidates)
            {
                var fromAi = decisions.TryGetValue(l.Key, out var d);
                var (relevant, reason) = fromAi ? d : rules.Fallback(l);
                if (relevant && rules.HardExclude(l) is { Excluded: true } hx) (relevant, reason) = (false, hx.Reason);
                if (relevant && fromAi && rules.RejectUnsupportedAi(l, reason) is { } why)
                {
                    Console.WriteLine($"[{feed.Key}] AI 'relevant' rejected: {l.Title} ({l.Company}) - {why} | AI said: {reason}");
                    (relevant, reason) = (false, "rule: " + why);
                }
                state.Jobs[l.Key].Relevant = relevant;
                state.Jobs[l.Key].RelevanceReason = reason;
                // Audit trail: experience-based rejections are the ones most likely to be wrong, so log them.
                if (!relevant && System.Text.RegularExpressions.Regex.IsMatch(reason, @"year|yrs|experience|senior|mid", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    Console.WriteLine($"[{feed.Key}] rejected (experience): {l.Title} ({l.Company}) - {reason}");
            }
        }

        // ---- 4. Diff against memory ----
        var (changes, newlyClosed) = Tracker.Apply(state, results, now, firstRun: isNewState);

        var nowMatching = reclassifying
            ? state.Jobs.Values.Where(t => t.Status == JobStatus.Open && t.Relevant == true && t.FirstSeen != now &&
                                           previouslyRelevant.TryGetValue(t.Listing.Key, out var was) && !was).ToList()
            : [];
        foreach (var t in nowMatching) { t.LastChange = ChangeKind.New; t.LastChangeAt = now; }
        var dropped = reclassifying
            ? state.Jobs.Values.Where(t => t.Status == JobStatus.Open && t.Relevant == false &&
                                           previouslyRelevant.TryGetValue(t.Listing.Key, out var was) && was).ToList()
            : [];
        var droppedCount = dropped.Count;
        foreach (var t in dropped) Console.WriteLine($"[{feed.Key}] dropped: {t.Listing.Title} ({t.Listing.Company}) - {t.RelevanceReason}");

        // ---- 5. Post ----
        JsonObject Embed(TrackedJob job, string heading, int colour, string? extra = null) =>
            DiscordNotifier.JobEmbed(job, heading, colour, extra, rules.Tag(job.Listing));

        var embeds = new List<JsonObject>();
        foreach (var c in changes.OrderBy(c => c.Kind))
        {
            var (heading, colour, extra) = c.Kind switch
            {
                ChangeKind.New => ("🆕", DiscordNotifier.Green, (string?)null),
                ChangeKind.Reopened => ("🔁 Reopened:", DiscordNotifier.Orange, "Was closed, now open again."),
                _ => ("🔁 Reposted:", DiscordNotifier.Purple,
                    c.RepostOf is { } o ? $"Similar to *{o.Listing.Title}* first seen {TimeZoneInfo.ConvertTime(o.FirstSeen, tz):d MMM yyyy}." : null)
            };
            embeds.Add(Embed(c.Job, heading, colour, extra));
        }

        if (isNewState)
        {
            var open = state.Jobs.Values.Where(j => j.Relevant == true && j.Status == JobStatus.Open)
                .OrderBy(j => j.Listing.Company).ToList();
            await discord.PostAsync(
                $"👋 **{feed.DisplayName} is set up.** First scan found **{open.Count}** relevant listing(s) open right now. " +
                "From now on you'll only get posts for new, reopened or reposted roles, plus a summary every Sunday.",
                open.Select(j => Embed(j, "📌", DiscordNotifier.Blue)).ToList(), ct);
        }
        else if (embeds.Count > 0)
        {
            await discord.PostAsync($"**{embeds.Count}** new listing(s)" + (aiNote.Length > 0 ? $" · _{aiNote}_" : ""), embeds, ct);
        }

        if (reclassifying && (nowMatching.Count > 0 || droppedCount > 0))
        {
            await discord.PostAsync(
                $"🔧 **Filters updated.** Re-checked everything that's open: {droppedCount} listing(s) no longer match and were dropped" +
                (nowMatching.Count > 0 ? $", {nowMatching.Count} now match:" : "."),
                nowMatching.Select(t => Embed(t, "🆕", DiscordNotifier.Green, "Already open; matches your updated filters."))
                    .Concat(dropped.Count > 0
                        ? [DiscordNotifier.TextEmbed("Dropped", string.Join("\n", dropped.Select(t =>
                            $"• [{t.Listing.Title}]({t.Listing.Url}) — {t.Listing.Company} · _{t.RelevanceReason}_")), DiscordNotifier.Grey)]
                        : [])
                    .ToList(), ct);
        }

        if (healthAlerts.Count > 0)
            await discord.PostAsync(null, [DiscordNotifier.TextEmbed("Source status", string.Join("\n", healthAlerts), DiscordNotifier.Red)], ct);

        Console.WriteLine($"[{feed.Key}] changes: {changes.Count}, newly closed: {newlyClosed.Count}, tracked: {state.Jobs.Count}, " +
                          $"relevant open: {state.Jobs.Values.Count(j => j.Relevant == true && j.Status == JobStatus.Open)}");
        state.LastRun = now;
        if (!dryRun) StateStore.Save(StatePath, state);
    }
}

public static class SourceStatus
{
    /// <summary>Error marker for optional sources whose API key isn't set.</summary>
    public const string NotConfigured = "not configured";
}

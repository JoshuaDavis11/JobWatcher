using System.Text;
using System.Text.Json.Nodes;
using JobWatcher.Backup.Core;

namespace JobWatcher.Backup;

/// <summary>Weekly Sunday summary so nothing gets missed.</summary>
public static class Digest
{
    public static async Task PostAsync(WatcherState state, DiscordNotifier discord, string feedName, IReadOnlyList<string> sourceNames, DateTimeOffset now, TimeZoneInfo tz, CancellationToken ct)
    {
        var weekAgo = now.AddDays(-7);
        // Paused sources are never fetched, so their listings would look open forever: leave them out.
        var relevant = state.Jobs.Values.Where(j => j.Relevant == true && sourceNames.Contains(j.Listing.Source)).ToList();
        var open = relevant.Where(j => j.Status == JobStatus.Open).ToList();

        var newThisWeek = open.Where(j => j.LastChangeAt >= weekAgo && j.LastChange == ChangeKind.New).ToList();
        var backThisWeek = open.Where(j => j.LastChangeAt >= weekAgo && j.LastChange is ChangeKind.Reopened or ChangeKind.Reposted).ToList();
        var closingSoon = open.Where(j => j.Listing.ClosesAt is { } c && c >= now && c <= now.AddDays(14))
                              .OrderBy(j => j.Listing.ClosesAt).ToList();
        var closedThisWeek = relevant.Where(j => j.Status == JobStatus.Closed && j.ClosedAt >= weekAgo).ToList();

        var embeds = new List<JsonObject>
        {
            Section("🆕 New this week", newThisWeek, DiscordNotifier.Green, tz),
            Section("🔁 Reopened / reposted this week", backThisWeek, DiscordNotifier.Purple, tz),
            Section("⏰ Closing within 14 days", closingSoon, DiscordNotifier.Orange, tz, showClose: true),
            Section("✅ Still open (everything live)", open.OrderBy(j => j.Listing.Company).ToList(), DiscordNotifier.Blue, tz),
            Section("❌ Closed this week", closedThisWeek, DiscordNotifier.Grey, tz),
        };

        var broken = state.Sources.Where(s => sourceNames.Contains(s.Key) && s.Value.ConsecutiveFailures > 0).ToList();
        if (broken.Count > 0)
            embeds.Add(DiscordNotifier.TextEmbed("⚠️ Sites that couldn't be checked",
                string.Join("\n", broken.Select(b => $"**{b.Key}**: failing for {b.Value.ConsecutiveFailures} run(s)")), DiscordNotifier.Red));

        var local = TimeZoneInfo.ConvertTime(now, tz);
        await discord.PostAsync($"📋 **Weekly summary: {feedName}** · week ending {local:ddd d MMM yyyy}", embeds, ct);
    }

    private static JsonObject Section(string title, List<TrackedJob> jobs, int colour, TimeZoneInfo tz, bool showClose = false)
    {
        if (jobs.Count == 0) return DiscordNotifier.TextEmbed(title, "_Nothing._", colour);
        var sb = new StringBuilder();
        foreach (var j in jobs)
        {
            var l = j.Listing;
            var line = $"• [{l.Title}]({l.Url}) — {l.Company}, {l.Location}";
            if (showClose && l.ClosesAt is { } c) line += $" · closes **{TimeZoneInfo.ConvertTime(c, tz):d MMM}**";
            if (sb.Length + line.Length > 3800) { sb.AppendLine($"…and {jobs.Count - jobs.IndexOf(j)} more"); break; }
            sb.AppendLine(line);
        }
        return DiscordNotifier.TextEmbed($"{title} ({jobs.Count})", sb.ToString(), colour);
    }
}

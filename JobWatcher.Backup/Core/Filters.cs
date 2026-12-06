using System.Text.RegularExpressions;

namespace JobWatcher.Backup.Core;

/// <summary>
/// Cheap, deterministic filters that run before (and instead of, if the AI is
/// unavailable) the AI relevance check.
/// </summary>
public static class Filters
{
    // Sydney + suburbs where data centres / rail depots actually sit.
    // Listings often name the suburb instead of "Sydney".
    private static readonly string[] SydneyArea =
    [
        "sydney", "greater sydney", "north ryde", "macquarie park", "artarmon", "alexandria", "lane cove",
        "eastern creek", "huntingwood", "marsden park", "kemps creek", "horsley park", "silverwater",
        "homebush", "flemington", "auburn", "clyde", "granville", "parramatta", "blacktown", "rooty hill",
        "erskine park", "minchinbury", "wetherill park", "smithfield", "chullora", "ultimo", "pyrmont",
        "mascot", "st leonards", "chatswood", "rydalmere", "sydenham", "redfern", "eveleigh", "hornsby",
        "penrith", "liverpool", "campbelltown", "sutherland", "strathfield", "burwood", "olympic park",
        "rhodes", "norwest", "baulkham hills", "castle hill", "botany", "banksmeadow", "moorebank",
        "ingleburn", "prestons", "western sydney", "2000",
    ];

    // Locations that mean "national program / many sites" and should be kept.
    private static readonly string[] NationalWords = ["various", "multiple", "nationwide", "anywhere in australia"];

    /// <summary>True if the listing is in the Sydney area (or is a national/various-location program).</summary>
    public static bool InSydneyArea(JobListing job)
    {
        var loc = job.Location.ToLowerInvariant();
        if (SydneyArea.Any(loc.Contains)) return true;
        if (NationalWords.Any(loc.Contains)) return true;
        // Programs listed as just "Australia" (e.g. Oracle's national trainee program).
        if (Regex.IsMatch(loc.Trim(), @"^(au|aus|australia)$")) return true;
        return false;
    }

    // Broad net: anything that *might* be a fit. The AI (or strict rules) narrows it down.
    private static readonly Regex RoleWords = new(
        @"data\s*cent(er|re)|datacent(er|re)|\bdc\b|technician|\btech\b|trainee|traineeship|apprentic|graduate|\bgrad\b|" +
        @"cadet|junior|entry[\s-]?level|associate|critical\s+(environment|facilit)|telecom|telecommunication|" +
        @"operational\s+technology|\bot\b|technology\s+systems|signal|remote\s+hands|it\s+support|service\s+desk|" +
        @"help\s*desk|infrastructure|hardware|deployment|break[\s/-]?fix|network\s+(technician|operations)|noc\b|" +
        @"expression\s+of\s+interest|intake",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool LooksPossiblyRelevant(JobListing job) =>
        RoleWords.IsMatch(job.Title) || RoleWords.IsMatch(job.Summary);

    // Entry-level signals that are enough on their own.
    private static readonly Regex EntryLevelWords = new(
        @"trainee|traineeship|apprentic|graduate|\bgrad\b|cadet|junior|entry[\s-]?level|remote\s+hands|expression\s+of\s+interest",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SeniorWords = new(
        @"\b(senior|sr\.?|lead|principal|manager|director|head|chief|architect|executive|vp|president|" +
        @"staff|expert|level\s+[3-9]|iii|iv|v|vi)\b|commissioning|design\s+(manager|engineer)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Professional / non-technician roles that usually need experience (kept only if they also say trainee/graduate etc).
    private static readonly Regex ExperiencedRoleWords = new(
        @"\b(engineer|developer|specialist|analyst|consultant|logistics|security|coordinator|planner|officer)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Fallback relevance rule used when the AI check is unavailable. Deliberately conservative:
    /// trainee / apprentice / graduate / junior roles, or technician roles in data centre / IT / telecoms,
    /// excluding senior titles and experienced professional roles.
    /// </summary>
    public static (bool Relevant, string Reason) StrictRule(JobListing job)
    {
        var title = job.Title;
        if (SeniorWords.IsMatch(title)) return (false, "keyword rule: senior/lead title");
        if (EntryLevelWords.IsMatch(title)) return (true, "keyword rule: trainee / apprentice / graduate / junior title");
        if (ExperiencedRoleWords.IsMatch(title)) return (false, "keyword rule: experienced professional role");
        if (Regex.IsMatch(title, @"technician", RegexOptions.IgnoreCase) &&
            Regex.IsMatch(title + " " + job.Summary, @"data|critical|telecom|network|\bit\b|hardware", RegexOptions.IgnoreCase))
            return (true, "keyword rule: data centre / IT technician role");
        return (false, "keyword rule: no entry-level match");
    }

    /// <summary>Normalised title used to spot reposts (same role, new job id).</summary>
    public static string NormaliseTitle(string title)
    {
        var t = title.ToLowerInvariant();
        t = Regex.Replace(t, @"\(.*?\)|\[.*?\]", " ");                 // drop "(6 months)", "(Sydney)" etc.
        t = Regex.Replace(t, @"datacent(er|re)|data\s+cent(er|re)", "datacenter");
        t = Regex.Replace(t, @"\b(sydney|nsw|australia|melbourne|20\d\d|intake|program(me)?)\b", " ");
        t = Regex.Replace(t, @"[^a-z0-9 ]", " ");
        return Regex.Replace(t, @"\s+", " ").Trim();
    }

    /// <summary>Word-overlap similarity (0..1) between two normalised titles.</summary>
    public static double TitleSimilarity(string a, string b)
    {
        var wa = NormaliseTitle(a).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var wb = NormaliseTitle(b).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (wa.Count == 0 || wb.Count == 0) return 0;
        var inter = wa.Intersect(wb).Count();
        return (double)inter / Math.Max(wa.Count, wb.Count);
    }
}

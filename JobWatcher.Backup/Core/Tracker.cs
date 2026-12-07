namespace JobWatcher.Backup.Core;

/// <summary>
/// Pure diff logic (no I/O) so it can be self-tested:
/// compares freshly fetched listings with remembered state and works out what's
/// new, reopened, reposted or closed.
/// </summary>
public static class Tracker
{
    /// <summary>A listing must be missing from this many successful runs in a row before it counts as closed.</summary>
    public const int MissesBeforeClosed = 2;

    /// <summary>How similar a new title must be to an old one (same company) to count as a repost.</summary>
    public const double RepostSimilarity = 0.75;

    /// <summary>Forget irrelevant listings we haven't seen for this long (keeps the state file small).</summary>
    public static readonly TimeSpan ForgetIrrelevantAfter = TimeSpan.FromDays(60);

    /// <summary>
    /// Step 1: record sightings. Returns listings that have never been classified (need a relevance decision).
    /// </summary>
    public static List<JobListing> RecordSightings(WatcherState state, IEnumerable<SourceResult> results, DateTimeOffset now)
    {
        var needClassifying = new List<JobListing>();
        foreach (var result in results.Where(r => r.Success))
        {
            foreach (var listing in result.Listings)
            {
                if (state.Jobs.TryGetValue(listing.Key, out var tracked))
                {
                    tracked.Listing = listing with { }; // refresh title/url/etc in case they changed
                    tracked.LastSeen = now;
                    tracked.MissedRuns = 0;
                    if (tracked.Relevant is null) needClassifying.Add(listing);
                }
                else
                {
                    state.Jobs[listing.Key] = new TrackedJob
                    {
                        Listing = listing, FirstSeen = now, LastSeen = now, Status = JobStatus.Open
                    };
                    needClassifying.Add(listing);
                }
            }
        }
        return needClassifying;
    }

    /// <summary>
    /// Step 2 (after classification): work out changes worth posting, and close listings that disappeared.
    /// Only sources that fetched successfully can close listings, so a broken site never causes false "closed" alerts.
    /// </summary>
    public static (List<JobChange> Changes, List<TrackedJob> NewlyClosed) Apply(
        WatcherState state, IEnumerable<SourceResult> results, DateTimeOffset now, bool firstRun)
    {
        var changes = new List<JobChange>();
        var newlyClosed = new List<TrackedJob>();
        var resultList = results.ToList();
        var okSources = resultList.Where(r => r.Success).Select(r => r.Source).ToHashSet();
        var seenKeys = resultList.Where(r => r.Success).SelectMany(r => r.Listings).Select(l => l.Key).ToHashSet();

        MarkSameRunDuplicates(state, now);

        foreach (var tracked in state.Jobs.Values)
        {
            var key = tracked.Listing.Key;
            var seenNow = seenKeys.Contains(key);

            if (seenNow)
            {
                if (tracked.Relevant != true) { tracked.Status = JobStatus.Open; continue; }

                if (tracked.FirstSeen == now)
                {
                    // Brand new id. Is it a repost of a role we've seen before?
                    var repostOf = FindRepostOf(state, tracked);

                    // Same job seen through a different source (e.g. Adzuna and the company's own board): don't post twice.
                    if (repostOf != null && repostOf.Status == JobStatus.Open && repostOf.Listing.Source != tracked.Listing.Source)
                    {
                        tracked.Relevant = false;
                        tracked.RelevanceReason = $"duplicate of {repostOf.Listing.Source} listing {repostOf.Listing.Id}";
                        tracked.Status = JobStatus.Open;
                        continue;
                    }
                    var kind = repostOf != null ? ChangeKind.Reposted : ChangeKind.New;
                    tracked.LastChange = kind;
                    tracked.LastChangeAt = now;
                    tracked.RepostOfKey = repostOf?.Listing.Key;
                    if (!firstRun) changes.Add(new JobChange(kind, tracked, repostOf));
                }
                else if (tracked.Status == JobStatus.Closed)
                {
                    tracked.LastChange = ChangeKind.Reopened;
                    tracked.LastChangeAt = now;
                    changes.Add(new JobChange(ChangeKind.Reopened, tracked));
                }
                tracked.Status = JobStatus.Open;
                tracked.ClosedAt = null;
            }
            else if (okSources.Contains(tracked.Listing.Source) && tracked.Status == JobStatus.Open)
            {
                tracked.MissedRuns++;
                if (tracked.MissedRuns >= MissesBeforeClosed)
                {
                    tracked.Status = JobStatus.Closed;
                    tracked.ClosedAt = now;
                    if (tracked.Relevant == true) newlyClosed.Add(tracked);
                }
            }
        }

        // Housekeeping: forget irrelevant listings not seen for a long time.
        foreach (var stale in state.Jobs.Values
                     .Where(t => t.Relevant == false && now - t.LastSeen > ForgetIrrelevantAfter)
                     .Select(t => t.Listing.Key).ToList())
            state.Jobs.Remove(stale);

        return (changes, newlyClosed);
    }

    /// <summary>Aggregators repeat jobs that also appear on the company's own board; prefer the company's listing.</summary>
    private static readonly HashSet<string> AggregatorSources = ["Adzuna", "Jooble"];

    /// <summary>
    /// The same job found through two sources in the same run (both brand new): keep one, mark the rest as duplicates.
    /// The company's own board wins over aggregators.
    /// </summary>
    private static void MarkSameRunDuplicates(WatcherState state, DateTimeOffset now)
    {
        var fresh = state.Jobs.Values
            .Where(t => t.FirstSeen == now && t.Relevant == true)
            .OrderBy(t => AggregatorSources.Contains(t.Listing.Source) ? 1 : 0)
            .ThenBy(t => t.Listing.Key, StringComparer.Ordinal)
            .ToList();
        var kept = new List<TrackedJob>();
        foreach (var t in fresh)
        {
            var dupOf = kept.FirstOrDefault(k => k.Listing.Source != t.Listing.Source &&
                                                 SameCompany(k.Listing.Company, t.Listing.Company) &&
                                                 Filters.TitleSimilarity(k.Listing.Title, t.Listing.Title) >= 0.9);
            if (dupOf == null) { kept.Add(t); continue; }
            t.Relevant = false;
            t.RelevanceReason = $"duplicate of {dupOf.Listing.Source} listing {dupOf.Listing.Id}";
        }
    }

    /// <summary>Company names differ between sources ("Atlassian" vs "Atlassian Pty Ltd"), so compare loosely.</summary>
    public static bool SameCompany(string a, string b)
    {
        static string N(string s) => System.Text.RegularExpressions.Regex.Replace(
            System.Text.RegularExpressions.Regex.Replace(s.ToLowerInvariant(), @"\b(pty|ltd|limited|inc|group|australia|au|corporation|corp|services)\b", " "),
            @"[^a-z0-9]", "");
        var (na, nb) = (N(a), N(b));
        if (na.Length == 0 || nb.Length == 0) return false;
        return na == nb || (na.Length >= 4 && nb.Contains(na)) || (nb.Length >= 4 && na.Contains(nb));
    }

    /// <summary>Same company, similar title, seen before this run (open or closed), different id.</summary>
    private static TrackedJob? FindRepostOf(WatcherState state, TrackedJob job) =>
        state.Jobs.Values
            .Where(o => o != job && o.Relevant == true && o.FirstSeen < job.FirstSeen &&
                        SameCompany(o.Listing.Company, job.Listing.Company) &&
                        Filters.TitleSimilarity(o.Listing.Title, job.Listing.Title) >= RepostSimilarity)
            .OrderByDescending(o => o.LastSeen)
            .FirstOrDefault();
}

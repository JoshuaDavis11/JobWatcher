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

    /// <summary>Same company, similar title, seen before this run (open or closed), different id.</summary>
    private static TrackedJob? FindRepostOf(WatcherState state, TrackedJob job) =>
        state.Jobs.Values
            .Where(o => o != job && o.Relevant == true && o.FirstSeen < job.FirstSeen &&
                        string.Equals(o.Listing.Company, job.Listing.Company, StringComparison.OrdinalIgnoreCase) &&
                        Filters.TitleSimilarity(o.Listing.Title, job.Listing.Title) >= RepostSimilarity)
            .OrderByDescending(o => o.LastSeen)
            .FirstOrDefault();
}

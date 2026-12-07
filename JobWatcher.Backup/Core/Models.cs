namespace JobWatcher.Backup.Core;

/// <summary>A single job listing as fetched from an employer's careers site.</summary>
public sealed record JobListing(
    string Source,          // e.g. "AWS", "Oracle", "NEXTDC"
    string Id,              // the employer's own job/requisition id
    string Title,
    string Company,
    string Location,
    string Url,
    DateTimeOffset? PostedAt = null,
    DateTimeOffset? ClosesAt = null,
    string Summary = "")
{
    /// <summary>Unique key across all sources.</summary>
    public string Key => $"{Source}:{Id}";
}

public enum JobStatus { Open, Closed }

/// <summary>What happened to a listing on this run (used for Discord posts).</summary>
public enum ChangeKind { New, Reopened, Reposted }

/// <summary>Everything we remember about a listing between runs.</summary>
public sealed class TrackedJob
{
    public required JobListing Listing { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Open;
    public DateTimeOffset FirstSeen { get; set; }
    public DateTimeOffset LastSeen { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>Consecutive successful runs where the listing was missing (closes at 2).</summary>
    public int MissedRuns { get; set; }

    /// <summary>null = not classified yet.</summary>
    public bool? Relevant { get; set; }
    public string? RelevanceReason { get; set; }

    /// <summary>Most recent change we notified about, and when.</summary>
    public ChangeKind? LastChange { get; set; }
    public DateTimeOffset? LastChangeAt { get; set; }
    public string? RepostOfKey { get; set; }
}

public sealed class SourceHealth
{
    public DateTimeOffset? LastSuccess { get; set; }
    public DateTimeOffset? LastFailure { get; set; }
    public string? LastError { get; set; }
    public int ConsecutiveFailures { get; set; }
    public bool FailureAlertSent { get; set; }
}

public sealed class WatcherState
{
    public int Version { get; set; } = 1;
    public DateTimeOffset? LastRun { get; set; }
    public DateTimeOffset? LastDigest { get; set; }

    /// <summary>GeminiClassifier.ProfileVersion used for the saved relevance decisions.</summary>
    public int ClassifierVersion { get; set; } = 1;
    public Dictionary<string, TrackedJob> Jobs { get; set; } = new();
    public Dictionary<string, SourceHealth> Sources { get; set; } = new();
}

/// <summary>A change worth posting about.</summary>
public sealed record JobChange(ChangeKind Kind, TrackedJob Job, TrackedJob? RepostOf = null);

/// <summary>Result of fetching one source.</summary>
public sealed record SourceResult(string Source, bool Success, IReadOnlyList<JobListing> Listings, string? Error = null);

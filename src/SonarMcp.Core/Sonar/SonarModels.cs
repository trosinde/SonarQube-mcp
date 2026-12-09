namespace SonarMcp.Core.Sonar;

public sealed record SonarProject(string Key, string Name, DateTimeOffset? LastAnalysis);

public enum FacetKind
{
    Severity,
    Category,
    Rule,
    Project,
    File,
}

public sealed record FacetValue(string Value, long Count);

/// <summary>A model-neutral issue search. The client translates it into Web API parameters.</summary>
public sealed record IssueQuery
{
    public IReadOnlyList<string> Projects { get; init; } = [];

    public IReadOnlyList<string> Rules { get; init; } = [];

    public IReadOnlyList<string> IssueKeys { get; init; } = [];

    public IReadOnlyList<Category> Categories { get; init; } = [];

    /// <summary>Severity values of the server's model (see <see cref="ServerCapabilities.Severities"/>).</summary>
    public IReadOnlyList<string> Severities { get; init; } = [];

    public string? Branch { get; init; }

    public string? PullRequest { get; init; }

    /// <summary>Only open findings (OPEN, CONFIRMED, REOPENED); false = also resolved ones (for single lookups).</summary>
    public bool OnlyOpen { get; init; } = true;

    /// <summary>Only findings a user resolved: accepted (won't fix) or false positive – what "reopen" applies to. Needs OnlyOpen = false.</summary>
    public bool OnlyResolvedByUser { get; init; }

    public IReadOnlyList<FacetKind> Facets { get; init; } = [];

    /// <summary>1..500; 1 for facet-only queries.</summary>
    public int PageSize { get; init; } = 1;

    public int Page { get; init; } = 1;

    /// <summary>Sort by file and line (bulk analysis).</summary>
    public bool SortByFileLine { get; init; }

    public bool WithComments { get; init; }

    public bool WithTransitions { get; init; }
}

public sealed record IssueImpact(Category Category, string Severity);

public sealed record IssueComment(DateTimeOffset? Date, string? User, string Text);

public sealed record SonarIssue
{
    public required string Key { get; init; }

    public required string Rule { get; init; }

    public required string Project { get; init; }

    /// <summary>Component key "project:path/to/File.java".</summary>
    public required string Component { get; init; }

    /// <summary>Set for findings on a non-main branch.</summary>
    public string? Branch { get; init; }

    public string? PullRequest { get; init; }

    public int? Line { get; init; }

    public int? EndLine { get; init; }

    public string Message { get; init; } = "";

    /// <summary>Highest severity in the server's model.</summary>
    public string? Severity { get; init; }

    public IReadOnlyList<IssueImpact> Impacts { get; init; } = [];

    public string? Status { get; init; }

    public string? Resolution { get; init; }

    public DateTimeOffset? CreationDate { get; init; }

    public DateTimeOffset? UpdateDate { get; init; }

    public string? Author { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];

    public IReadOnlyList<IssueComment> Comments { get; init; } = [];

    public IReadOnlyList<string> Transitions { get; init; } = [];

    /// <summary>File path inside the project ("src/Main.java"). Project keys may contain ":" themselves.</summary>
    public string Path =>
        Project.Length > 0 && Component.StartsWith(Project + ":", StringComparison.Ordinal) ? Component[(Project.Length + 1)..]
        : Component.Contains(':') ? Component[(Component.IndexOf(':') + 1)..]
        : Component;
}

public sealed record IssuePage(long Total, IReadOnlyList<SonarIssue> Issues, IReadOnlyDictionary<FacetKind, IReadOnlyList<FacetValue>> Facets)
{
    /// <summary>The issue search returns at most 10,000 results per query.</summary>
    public const int SearchLimit = 10_000;

    public const int MaxPageSize = 500;

    public IReadOnlyList<FacetValue> Facet(FacetKind kind) => Facets.TryGetValue(kind, out var v) ? v : [];
}

public sealed record RuleInfo
{
    public required string Key { get; init; }

    public string Name { get; init; } = "";

    public string? Language { get; init; }

    /// <summary>Plain-text description (HTML removed).</summary>
    public string Description { get; init; } = "";

    public IReadOnlyList<IssueImpact> Impacts { get; init; } = [];

    /// <summary>Default severity in the server's model.</summary>
    public string? Severity { get; init; }
}

public sealed record SourceLine(int Line, string Code);

public sealed record BranchInfo(string Name, bool IsMain, string? Type, string? QualityGate, DateTimeOffset? AnalysisDate, bool? ExcludedFromPurge);

public sealed record PullRequestInfo(string Key, string? Title, string? Branch, string? Base, string? QualityGate, DateTimeOffset? AnalysisDate);

public sealed record ChangelogDiff(string Key, string? OldValue, string? NewValue);

public sealed record ChangelogEntry(DateTimeOffset? Date, string? User, IReadOnlyList<ChangelogDiff> Diffs);

/// <summary>
/// Typed access to the SonarQube Web API (GET only). The production implementation is
/// <see cref="SonarClient"/>; tests use an in-memory fake.
/// </summary>
public interface ISonarClient
{
    ServerCapabilities Capabilities { get; }

    Task<IReadOnlyList<SonarProject>> SearchProjectsAsync(CancellationToken ct);

    Task<IssuePage> SearchIssuesAsync(IssueQuery query, CancellationToken ct);

    Task<RuleInfo> GetRuleAsync(string ruleKey, CancellationToken ct);

    Task<IReadOnlyList<SourceLine>> GetSourceLinesAsync(string component, int from, int to, string? branch, string? pullRequest, CancellationToken ct);

    Task<IReadOnlyList<BranchInfo>> ListBranchesAsync(string project, CancellationToken ct);

    Task<IReadOnlyList<PullRequestInfo>> ListPullRequestsAsync(string project, CancellationToken ct);

    Task<IReadOnlyList<ChangelogEntry>> GetChangelogAsync(string issueKey, CancellationToken ct);
}

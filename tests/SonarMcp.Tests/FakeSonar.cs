using SonarMcp.Core.Sonar;

namespace SonarMcp.Tests;

/// <summary>
/// In-memory SonarQube behind <see cref="ISonarClient"/>: filters, facets and paging like the Web API,
/// and records every request so tests can check the data load.
/// </summary>
internal sealed class FakeSonar(ServerCapabilities capabilities) : ISonarClient, ISonarWriter
{
    /// <summary>Every write request: (kind, keys, transition, comment).</summary>
    public List<(string Kind, IReadOnlyList<string> Keys, string? Transition, string? Comment)> Writes { get; } = [];

    /// <summary>Makes every write fail like SonarQube without "Administer Issues".</summary>
    public bool RefuseWrites { get; set; }

    private DateTimeOffset _clock = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    public ServerCapabilities Capabilities { get; } = capabilities;

    public List<SonarProject> Projects { get; } = [];

    public List<SonarIssue> Issues { get; } = [];

    public Dictionary<string, RuleInfo> Rules { get; } = [];

    public Dictionary<string, List<BranchInfo>> Branches { get; } = [];

    public Dictionary<string, List<PullRequestInfo>> PullRequests { get; } = [];

    public Dictionary<string, List<ChangelogEntry>> Changelogs { get; } = [];

    public List<IssueQuery> Queries { get; } = [];

    /// <summary>Projects the token may not browse: searches naming them answer 403.</summary>
    public HashSet<string> Forbidden { get; } = [];

    public List<(string Component, int From, int To)> SourceRequests { get; } = [];

    public int ProjectSearches { get; private set; }

    public int RuleRequests { get; private set; }

    public static FakeSonar Sample(string version = "10.8.0.100206", string? edition = "enterprise")
    {
        var s = new FakeSonar(ServerCapabilities.From(version, edition));
        var analysed = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        s.Projects.AddRange([
            new SonarProject("SHOP", "Web Shop", analysed),
            new SonarProject("OPS", "OPS", analysed.AddDays(-1)),
            new SonarProject("LEGACY", "Legacy Tool", null),
        ]);

        s.Add("AX1", "SHOP", "src/Db.java", 10, "java:S2077", (Category.Security, "BLOCKER"));
        s.Add("AX2", "SHOP", "src/Db.java", 40, "java:S2077", (Category.Security, "BLOCKER"));
        s.Add("AX3", "SHOP", "src/Repo.java", 5, "java:S2077", (Category.Security, "HIGH"));
        s.Add("AX4", "SHOP", "src/Db.java", 12, "java:S1192", (Category.Maintainability, "LOW"));
        s.Add("AX5", "SHOP", "src/Svc.java", 7, "java:S2259", (Category.Reliability, "HIGH"), (Category.Maintainability, "MEDIUM"));
        s.Add("AX6", "SHOP", "src/Db.java", 30, "java:S1192", (Category.Maintainability, "LOW"));
        s.Issues[^1] = s.Issues[^1] with { Status = "CLOSED", Resolution = "FIXED" };
        s.Add("AX7", "SHOP", "src/Db.java", 10, "java:S2077", (Category.Security, "BLOCKER"));
        s.Issues[^1] = s.Issues[^1] with { Branch = "develop" };
        s.Add("BX1", "OPS", "src/Main.java", 3, "java:S2077", (Category.Security, "BLOCKER"));
        s.Add("BX2", "OPS", "src/Main.java", 20, "java:S1192", (Category.Maintainability, "LOW"));

        s.Rules["java:S2077"] = new RuleInfo
        {
            Key = "java:S2077",
            Name = "Formatting SQL queries is security-sensitive",
            Language = "Java",
            Description = "Formatted SQL queries can be difficult to maintain and debug.",
            Impacts = [new IssueImpact(Category.Security, "BLOCKER")],
            Severity = "BLOCKER",
        };
        s.Rules["java:S1192"] = new RuleInfo
        {
            Key = "java:S1192",
            Name = "String literals should not be duplicated",
            Language = "Java",
            Description = "Duplicated string literals make refactoring error-prone.",
            Impacts = [new IssueImpact(Category.Maintainability, "LOW")],
            Severity = "LOW",
        };
        s.Rules["java:S2259"] = new RuleInfo
        {
            Key = "java:S2259",
            Name = "Null pointers should not be dereferenced",
            Language = "Java",
            Description = "A reference to null should never be dereferenced.",
            Impacts = [new IssueImpact(Category.Reliability, "HIGH"), new IssueImpact(Category.Maintainability, "MEDIUM")],
            Severity = "HIGH",
        };

        s.Branches["SHOP"] = [new BranchInfo("main", true, "BRANCH", "OK", analysed, true), new BranchInfo("develop", false, "BRANCH", "ERROR", analysed.AddDays(-2), false)];
        s.Branches["OPS"] = [new BranchInfo("main", true, "BRANCH", "OK", analysed.AddDays(-1), true)];
        s.Branches["LEGACY"] = [new BranchInfo("main", true, "BRANCH", null, null, true)];
        s.PullRequests["SHOP"] = [new PullRequestInfo("17", "Add checkout", "feature/checkout", "main", "OK", analysed)];
        s.Changelogs["AX1"] = [new ChangelogEntry(analysed, "Max Muster", [new ChangelogDiff("status", "OPEN", "CONFIRMED")])];
        return s;
    }

    public FakeSonar Add(string key, string project, string path, int? line, string rule, params (Category Category, string Severity)[] impacts)
    {
        var legacy = Capabilities.Model == SeverityModel.Legacy;
        Issues.Add(new SonarIssue
        {
            Key = key,
            Rule = rule,
            Project = project,
            Component = project + ":" + path,
            Line = line,
            Message = $"Finding {key} in {path}",
            Severity = impacts.OrderBy(i => Capabilities.Rank(i.Severity)).First().Severity,
            Impacts = impacts.Select(i => new IssueImpact(i.Category, i.Severity)).Take(legacy ? 1 : int.MaxValue).ToList(),
            Status = "OPEN",
            UpdateDate = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero),
            Comments = key == "AX1" ? [new IssueComment(null, "Max Muster", "Looks real.")] : [],
            Transitions = ["confirm", Capabilities.AcceptTransition, "falsepositive"],
        });
        return this;
    }

    public Task<IReadOnlyList<SonarProject>> SearchProjectsAsync(CancellationToken ct)
    {
        ProjectSearches++;
        return Task.FromResult<IReadOnlyList<SonarProject>>(Projects.ToList());
    }

    public Task<IssuePage> SearchIssuesAsync(IssueQuery q, CancellationToken ct)
    {
        lock (Queries)
        {
            Queries.Add(q);
        }

        if (q.Projects.Any(Forbidden.Contains))
        {
            throw new SonarApiException(SonarErrorKind.Forbidden, "No permission (403)", 403);
        }

        // Like SonarQube (checked against 26.12): the file facet needs a project filter.
        if (q.Facets.Contains(FacetKind.File) && q.Projects.Count == 0)
        {
            throw new SonarApiException(SonarErrorKind.BadRequest, "Facet(s) 'files' require to also filter by project");
        }

        // Like SonarQube (checked against 26.5): an unknown branch or pull request is no 404 – the search
        // is empty, and with the file facet it fails like a search without a project filter.
        var unknownRef = q.Projects.Count == 1
            && ((q.Branch is not null && Branches.TryGetValue(q.Projects[0], out var bs) && !bs.Any(b => b.Name == q.Branch))
                || (q.PullRequest is not null && !PullRequests.GetValueOrDefault(q.Projects[0], []).Any(p => p.Key == q.PullRequest)));
        if (unknownRef)
        {
            if (q.Facets.Contains(FacetKind.File))
            {
                throw new SonarApiException(SonarErrorKind.BadRequest, "Facet(s) 'files' require to also filter by project", 400);
            }

            return Task.FromResult(new IssuePage(0, [], q.Facets.ToDictionary(f => f, f => (IReadOnlyList<FacetValue>)[])));
        }

        var mainBranches = Branches.Values.SelectMany(b => b).Where(b => b.IsMain).Select(b => b.Name).ToHashSet();
        var filtered = Issues.Where(i =>
            (q.Projects.Count == 0 || q.Projects.Contains(i.Project))
            && (q.Rules.Count == 0 || q.Rules.Contains(i.Rule))
            && (q.IssueKeys.Count == 0 || q.IssueKeys.Contains(i.Key))
            && (q.IssueKeys.Count > 0 || (q.PullRequest is not null ? i.PullRequest == q.PullRequest : q.Branch is null || mainBranches.Contains(q.Branch) ? i.Branch is null && i.PullRequest is null : i.Branch == q.Branch))
            && (!q.OnlyOpen || i.Status is "OPEN" or "CONFIRMED" or "REOPENED")
            && (!q.OnlyResolvedByUser || i.Status is "ACCEPTED" or "FALSE_POSITIVE" || i.Resolution is "WONTFIX" or "FALSE-POSITIVE")
            && (q.Categories.Count == 0 || i.Impacts.Any(x => q.Categories.Contains(x.Category)))
            && (q.Severities.Count == 0 || i.Impacts.Any(x => q.Severities.Contains(x.Severity) && (q.Categories.Count == 0 || q.Categories.Contains(x.Category)))))
            .ToList();
        if (q.SortByFileLine)
        {
            filtered = filtered.OrderBy(i => i.Component, StringComparer.Ordinal).ThenBy(i => i.Line ?? 0).ToList();
        }

        var facets = new Dictionary<FacetKind, IReadOnlyList<FacetValue>>();
        foreach (var f in q.Facets)
        {
            IEnumerable<string> Values(SonarIssue i) => f switch
            {
                FacetKind.Severity => i.Impacts.Where(x => q.Categories.Count == 0 || q.Categories.Contains(x.Category)).Select(x => x.Severity).Distinct(),
                FacetKind.Category => i.Impacts.Select(x => x.Category.ToString()).Distinct(),
                FacetKind.Rule => [i.Rule],
                FacetKind.Project => [i.Project],
                _ => [i.Component],
            };

            facets[f] = filtered.SelectMany(Values).GroupBy(v => v).Select(g => new FacetValue(g.Key, g.Count())).OrderByDescending(v => v.Count).ToList();
        }

        var page = filtered.Skip((q.Page - 1) * q.PageSize).Take(q.PageSize).ToList();
        return Task.FromResult(new IssuePage(filtered.Count, page, facets));
    }

    // ---- ISonarWriter ----------------------------------------------------------------------------

    public Task AddCommentAsync(string issueKey, string text, CancellationToken ct)
    {
        Writes.Add(("add_comment", [issueKey], null, text));
        Refuse();
        Comment(issueKey, text);
        return Task.CompletedTask;
    }

    public Task DoTransitionAsync(string issueKey, string transition, CancellationToken ct)
    {
        Writes.Add(("do_transition", [issueKey], transition, null));
        Refuse();
        if (!Transition(issueKey, transition))
        {
            throw new SonarApiException(SonarErrorKind.BadRequest, $"Transition {transition} not allowed", 400);
        }

        return Task.CompletedTask;
    }

    public Task<BulkChangeResult> BulkChangeAsync(IReadOnlyList<string> issueKeys, string? transition, string? comment, CancellationToken ct)
    {
        Writes.Add(("bulk_change", issueKeys, transition, comment));
        Refuse();
        var success = 0;
        foreach (var key in issueKeys)
        {
            if (transition is not null && !Transition(key, transition))
            {
                continue;
            }

            if (comment is not null)
            {
                Comment(key, comment);
            }

            success++;
        }

        return Task.FromResult(new BulkChangeResult(issueKeys.Count, success, issueKeys.Count - success, 0));
    }

    /// <summary>Simulates someone else changing a finding after a dry run.</summary>
    public void Touch(string key) => Comment(key, "edited in SonarQube");

    private void Refuse()
    {
        if (RefuseWrites)
        {
            throw new SonarApiException(SonarErrorKind.Forbidden, "No permission (403) – Administer Issues missing", 403);
        }
    }

    private void Comment(string key, string text)
    {
        var i = Issues.FindIndex(x => x.Key == key);
        if (i >= 0)
        {
            _clock = _clock.AddMinutes(1);
            Issues[i] = Issues[i] with { Comments = [.. Issues[i].Comments, new IssueComment(_clock, "Max Muster", text)], UpdateDate = _clock };
        }
    }

    private bool Transition(string key, string transition)
    {
        var i = Issues.FindIndex(x => x.Key == key);
        if (i < 0 || !Issues[i].Transitions.Contains(transition))
        {
            return false;
        }

        var modern = Capabilities.HasIssueStatuses;
        _clock = _clock.AddMinutes(1);
        Issues[i] = transition switch
        {
            "reopen" => Issues[i] with { Status = modern ? "OPEN" : "REOPENED", Resolution = null, Transitions = ["confirm", Capabilities.AcceptTransition, "falsepositive"] },
            "falsepositive" => Issues[i] with { Status = modern ? "FALSE_POSITIVE" : "RESOLVED", Resolution = "FALSE-POSITIVE", Transitions = ["reopen"] },
            _ => Issues[i] with { Status = modern ? "ACCEPTED" : "RESOLVED", Resolution = "WONTFIX", Transitions = ["reopen"] },
        } with { UpdateDate = _clock };
        return true;
    }

    public Task<RuleInfo> GetRuleAsync(string ruleKey, CancellationToken ct)
    {
        RuleRequests++;
        return Rules.TryGetValue(ruleKey, out var r)
            ? Task.FromResult(r)
            : throw new SonarApiException(SonarErrorKind.NotFound, $"Rule {ruleKey} not found", 404);
    }

    public Task<IReadOnlyList<SourceLine>> GetSourceLinesAsync(string component, int from, int to, string? branch, string? pullRequest, CancellationToken ct)
    {
        lock (SourceRequests)
        {
            SourceRequests.Add((component, from, to));
        }

        var file = component[(component.IndexOf(':') + 1)..];
        return Task.FromResult<IReadOnlyList<SourceLine>>(Enumerable.Range(from, Math.Max(0, Math.Min(to, 60) - from + 1))
            .Select(n => new SourceLine(n, $"code {file} line {n}")).ToList());
    }

    public Task<IReadOnlyList<BranchInfo>> ListBranchesAsync(string project, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<BranchInfo>>(Branches.TryGetValue(project, out var b) ? b : []);

    public Task<IReadOnlyList<PullRequestInfo>> ListPullRequestsAsync(string project, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PullRequestInfo>>(PullRequests.TryGetValue(project, out var p) ? p : []);

    public Task<IReadOnlyList<ChangelogEntry>> GetChangelogAsync(string issueKey, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ChangelogEntry>>(Changelogs.TryGetValue(issueKey, out var c) ? c : []);
}

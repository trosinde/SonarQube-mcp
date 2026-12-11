using System.Text.Json.Nodes;
using SonarMcp.Core.Sonar;

namespace SonarMcp.Core.Tools;

internal static class FindingTools
{
    public const int MaxRuleDescription = 4_000;
    public const int MaxContextLinesBulk = 20;
    public const int MaxContextLinesSingle = 50;

    /// <summary>Projects per issue search request (keeps the URL short).</summary>
    public const int ProjectChunk = 50;

    public static readonly ToolDefinition FindingsByRule = new(
        "sonar_findings_by_rule",
        ToolGroup.Findings,
        "Open findings grouped by rule (kind of defect): rule key, name, category, severity, count in total and per project, number of affected files. "
        + "Sorted by severity, then count. Numbers only, no single findings. Use after sonar_overview; then sonar_analyze_rule for one rule.",
        Schema.Create()
            .Instance()
            .Projects()
            .Categories()
            .Severities()
            .Branch()
            .Int("limit", "Maximum number of rules (default 50).", minimum: 1, maximum: 200)
            .Build(),
        RunByRuleAsync);

    public static readonly ToolDefinition AnalyzeRule = new(
        "sonar_analyze_rule",
        ToolGroup.Findings,
        "Bulk analysis of all open findings of one rule: the rule description once, then every finding with project, file, line, message and the code around it. "
        + "Findings in the same file are grouped and share one code excerpt. Paged by a fixed size budget; the answer says how many findings follow. "
        + "Use to judge many similar findings together (real problem, acceptable, false positive).",
        Schema.Create()
            .Str("ruleKey", "Rule key, e.g. java:S2077 (from sonar_findings_by_rule).", required: true)
            .Instance()
            .Projects()
            .Severities()
            .Branch()
            .Int("contextLines", "Lines of code before and after each finding (default 5, max 20).", minimum: 0, maximum: MaxContextLinesBulk)
            .Int("page", "Page number (default 1).", minimum: 1)
            .Build(),
        RunAnalyzeRuleAsync);

    public static readonly ToolDefinition GetFinding = new(
        "sonar_get_finding",
        ToolGroup.Findings,
        "One finding in detail: larger code excerpt, rule description, status, comments and change history. Use only when the bulk view of sonar_analyze_rule is not enough.",
        Schema.Create()
            .Str("findingKey", "Key of the finding (from sonar_analyze_rule).", required: true)
            .Instance()
            .Int("contextLines", "Lines of code before and after the finding (default 10, max 50).", minimum: 0, maximum: MaxContextLinesSingle)
            .Build(),
        RunGetFindingAsync);

    // ---- sonar_findings_by_rule ---------------------------------------------------------------

    private sealed record RuleRow(string Key, long Count, Dictionary<string, long> Severities)
    {
        public int Rank { get; set; } = int.MaxValue;
    }

    private static async Task<string> RunByRuleAsync(ToolInvocation inv)
    {
        var session = inv.Sonar;
        var caps = session.Capabilities;
        var ct = inv.CancellationToken;
        var (branch, pr) = Scope.Branch(inv);
        var categories = Scope.Categories(inv);
        var severities = Scope.Severities(inv);
        var limit = inv.Args.IntOr("limit", session.Settings.MaxRules, 1, 200);
        var selection = await Scope.ProjectsAsync(inv).ConfigureAwait(false);
        var chunks = ProjectChunks(selection, branch, pr);
        await Scope.EnsureRefAsync(inv, selection.Projects[0].Key, branch, pr).ConfigureAwait(false);

        // SonarQube answers the file facet only with a project filter: name the projects when they fit
        // into one request, otherwise leave the file counts out.
        if (chunks is [{ Count: 0 }] && selection.Projects.Count is > 0 and <= ProjectChunk)
        {
            chunks = [selection.Projects.Select(p => p.Key).ToList()];
        }

        var withFiles = chunks.All(c => c.Count > 0);
        FacetKind[] fileFacet = withFiles ? [FacetKind.File] : [];

        var baseQuery = new IssueQuery { Categories = categories, Severities = severities, Branch = branch, PullRequest = pr, PageSize = 1 };

        // 1) exact totals per rule and the distinct files, 2) per severity the rule counts (for sorting and the breakdown).
        var distinctFiles = new Dictionary<string, long>(StringComparer.Ordinal);
        var totalsTask = FacetAsync(inv, chunks, baseQuery with { Facets = [FacetKind.Rule, .. fileFacet] }, FacetKind.Rule, withFiles ? distinctFiles : null);
        var sevList = severities.Count > 0 ? severities : caps.Severities;
        var perSeverityTasks = sevList.Select(s => FacetAsync(inv, chunks, baseQuery with { Severities = [s], Facets = [FacetKind.Rule] }, FacetKind.Rule)).ToList();
        var (ruleTotals, grand) = await totalsTask.ConfigureAwait(false);
        var perSeverity = await Task.WhenAll(perSeverityTasks).ConfigureAwait(false);

        var rows = ruleTotals.Select(kv => new RuleRow(kv.Key, kv.Value, new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase))).ToDictionary(r => r.Key);
        for (var i = 0; i < sevList.Count; i++)
        {
            foreach (var (rule, n) in perSeverity[i].Counts)
            {
                if (rows.TryGetValue(rule, out var row))
                {
                    row.Severities[sevList[i]] = n;
                    row.Rank = Math.Min(row.Rank, caps.Rank(sevList[i]));
                }
            }
        }

        var ordered = rows.Values.OrderBy(r => r.Rank).ThenByDescending(r => r.Count).ThenBy(r => r.Key, StringComparer.Ordinal).ToList();
        var shown = ordered.Take(limit).ToList();

        // 3) per shown rule: counts per project and number of files; rule name from the cache.
        var details = await Task.WhenAll(shown.Select(async r =>
        {
            var ruleTask = SafeRuleAsync(session, r.Key, ct);
            var projects = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            long files = 0;
            var filesCapped = false;
            foreach (var chunk in chunks)
            {
                var page = await session.Client.SearchIssuesAsync(baseQuery with { Projects = chunk, Rules = [r.Key], Facets = [FacetKind.Project, .. fileFacet] }, ct).ConfigureAwait(false);
                foreach (var v in page.Facet(FacetKind.Project))
                {
                    projects[v.Value] = projects.GetValueOrDefault(v.Value) + v.Count;
                }

                var f = page.Facet(FacetKind.File);
                files += f.Count;
                filesCapped |= f.Count >= FacetLimit;
            }

            return (Row: r, Rule: await ruleTask.ConfigureAwait(false), Projects: projects, Files: files, FilesCapped: filesCapped);
        })).ConfigureAwait(false);

        inv.FindingCount = grand;
        // Files over all rules, not the sum per rule: a file with findings of two rules counts once.
        var summary = $"{Output.Count(grand, "open finding")} in {Output.Count(rows.Count, "rule")}"
            + (shown.Count < rows.Count ? $" (top {shown.Count} shown)" : "")
            + (withFiles ? $", {Output.Count(distinctFiles.Count, "file")}" + (distinctFiles.Count >= FacetLimit ? "+" : "") : "");

        var notes = new List<string>(selection.Notes);
        if (!withFiles)
        {
            notes.Add($"File counts need a project filter in SonarQube and are shown for up to {ProjectChunk} projects – pass “projects” to see them.");
        }
        if (grand >= IssuePage.SearchLimit)
        {
            notes.Add("SonarQube counts at most 10,000 findings per query – narrow with projects, category or severity.");
        }

        var body = new JsonObject
        {
            ["instance"] = session.Instance.Name,
            ["severityModel"] = caps.ModelName,
            ["branch"] = branch,
            ["pullRequest"] = pr,
            ["filter"] = new JsonObject
            {
                ["category"] = Output.Strings(categories.Select(c => c.ToString())),
                ["severity"] = Output.Strings(severities),
                ["projects"] = selection.IsAll ? null : Output.Strings(selection.Projects.Select(p => p.Key)),
            },
            ["totalFindings"] = grand,
            ["rules"] = Output.Array(details.Select(d => (JsonNode?)new JsonObject
            {
                ["key"] = d.Row.Key,
                ["name"] = d.Rule?.Name,
                ["category"] = d.Rule is null ? null : Output.Strings(d.Rule.Impacts.Select(x => x.Category.ToString()).Distinct()),
                ["severity"] = d.Row.Rank == int.MaxValue ? null : caps.Severities[d.Row.Rank],
                ["severities"] = d.Row.Severities.Count > 1 ? SeverityJson(d.Row.Severities, caps) : null,
                ["count"] = d.Row.Count,
                ["files"] = !withFiles ? null : d.FilesCapped ? $"{d.Files}+" : d.Files,
                ["projects"] = ProjectsJson(d.Projects),
            })),
            ["omittedRules"] = rows.Count > shown.Count ? rows.Count - shown.Count : null,
            ["notes"] = Output.Strings(notes),
        };
        return Output.Format(summary, body);
    }

    private static JsonObject SeverityJson(Dictionary<string, long> counts, ServerCapabilities caps)
    {
        var o = new JsonObject();
        foreach (var s in caps.Severities.Where(counts.ContainsKey))
        {
            o[s] = counts[s];
        }

        return o;
    }

    private static JsonObject ProjectsJson(Dictionary<string, long> counts)
    {
        var o = new JsonObject();
        foreach (var (k, v) in counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal))
        {
            o[k] = v;
        }

        return o;
    }

    /// <summary>SonarQube returns at most 100 values per facet.</summary>
    private const int FacetLimit = 100;

    /// <summary>Counts of one facet over all chunks; <paramref name="files"/> optionally collects the file facet of the same requests.</summary>
    private static async Task<(Dictionary<string, long> Counts, long Total)> FacetAsync(ToolInvocation inv, IReadOnlyList<IReadOnlyList<string>> chunks, IssueQuery query, FacetKind facet,
        Dictionary<string, long>? files = null)
    {
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        long total = 0;
        foreach (var chunk in chunks)
        {
            var page = await inv.Sonar.Client.SearchIssuesAsync(query with { Projects = chunk }, inv.CancellationToken).ConfigureAwait(false);
            total += page.Total;
            foreach (var v in page.Facet(facet))
            {
                counts[v.Value] = counts.GetValueOrDefault(v.Value) + v.Count;
            }

            if (files is not null)
            {
                // Chunks hold different projects: prefix the project so equal paths stay apart.
                foreach (var v in page.Facet(FacetKind.File))
                {
                    files[string.Join(",", chunk) + "|" + v.Value] = v.Count;
                }
            }
        }

        return (counts, total);
    }

    /// <summary>
    /// Project lists for issue searches: none when all projects are wanted (one request without
    /// filter), else chunks of 50 keys. Branches need exactly one project.
    /// </summary>
    private static List<IReadOnlyList<string>> ProjectChunks(Scope.Selection selection, string? branch, string? pr)
    {
        if ((branch is not null || pr is not null) && selection.Projects.Count != 1)
        {
            throw new ToolArgumentException("“branch” and “pullRequest” need exactly one project in “projects”.");
        }

        if (selection.IsAll && branch is null && pr is null)
        {
            return [[]];
        }

        return selection.Projects.Select(p => p.Key).Chunk(ProjectChunk).Select(c => (IReadOnlyList<string>)c).ToList();
    }

    private static async Task<RuleInfo?> SafeRuleAsync(SonarSession session, string key, CancellationToken ct)
    {
        try
        {
            return await session.RuleAsync(key, ct).ConfigureAwait(false);
        }
        catch (SonarApiException ex) when (ex.Kind is SonarErrorKind.NotFound or SonarErrorKind.Forbidden)
        {
            return null;
        }
    }

    // ---- sonar_analyze_rule -------------------------------------------------------------------

    internal sealed record FileGroup(string Project, string Component, string Path, IReadOnlyList<SonarIssue> Issues);

    private static async Task<string> RunAnalyzeRuleAsync(ToolInvocation inv)
    {
        var session = inv.Sonar;
        var caps = session.Capabilities;
        var ct = inv.CancellationToken;
        var ruleKey = inv.Args.RequiredString("ruleKey");
        var (branch, pr) = Scope.Branch(inv);
        var severities = Scope.Severities(inv);
        var context = inv.Args.IntOr("contextLines", 5, 0, MaxContextLinesBulk);
        var pageNo = inv.Args.IntOr("page", 1, 1);
        var selection = await Scope.ProjectsAsync(inv).ConfigureAwait(false);
        var chunks = ProjectChunks(selection, branch, pr);
        await Scope.EnsureRefAsync(inv, selection.Projects[0].Key, branch, pr).ConfigureAwait(false);

        var ruleTask = SafeRuleAsync(session, ruleKey, ct);
        var (issues, total) = await LoadIssuesAsync(inv, chunks, new IssueQuery
        {
            Rules = [ruleKey],
            Severities = severities,
            Branch = branch,
            PullRequest = pr,
            PageSize = IssuePage.MaxPageSize,
            SortByFileLine = true,
        }, selection.Projects.Count == 1 ? selection.Projects[0].Key : null).ConfigureAwait(false);
        var rule = await ruleTask.ConfigureAwait(false);

        var groups = issues
            .GroupBy(i => i.Component, StringComparer.Ordinal)
            .Select(g => new FileGroup(g.First().Project, g.Key, g.First().Path, g.OrderBy(i => i.Line ?? 0).ToList()))
            .OrderBy(g => g.Project, StringComparer.Ordinal).ThenBy(g => g.Path, StringComparer.Ordinal)
            .ToList();

        var descriptionBudget = Math.Min(MaxRuleDescription, rule?.Description.Length ?? 0);
        var pages = Paginate(groups, session.Settings.PageBudgetChars - descriptionBudget, context);
        if (pages.Count == 0)
        {
            pages.Add([]);
        }

        if (pageNo > pages.Count)
        {
            throw new ToolArgumentException($"Page {pageNo} does not exist – there are {pages.Count} page(s).");
        }

        var current = pages[pageNo - 1];
        var files = await Task.WhenAll(current.Select(async g =>
        {
            var lines = g.Issues.Where(i => i.Line is > 0).Select(i => i.Line!.Value).ToList();
            var code = lines.Count == 0 ? "" : await CodeSnippets.LoadAsync(session.Client, g.Component, lines, context, branch, pr, ct).ConfigureAwait(false);
            return (JsonNode)new JsonObject
            {
                ["project"] = g.Project,
                ["path"] = g.Path,
                ["findings"] = Output.Array(g.Issues.Select(i => (JsonNode?)new JsonObject
                {
                    ["key"] = i.Key,
                    ["line"] = i.Line,
                    ["severity"] = i.Severity,
                    ["message"] = i.Message,
                    ["status"] = i.Status is "OPEN" ? null : i.Status,
                })),
                ["code"] = code,
            };
        })).ConfigureAwait(false);

        var onPage = current.Sum(g => g.Issues.Count);
        var before = pages.Take(pageNo - 1).Sum(p => p.Sum(g => g.Issues.Count));
        var remaining = issues.Count - before - onPage;
        inv.FindingCount = onPage;

        var summary = $"{Output.Count(issues.Count, "open finding")} of rule {ruleKey}"
            + (rule?.Name is { Length: > 0 } n ? $" ({n})" : "")
            + $" in {Output.Count(groups.Count, "file")}; page {pageNo}/{pages.Count} with {onPage}"
            + (remaining > 0 ? $", {remaining} on the next pages" : "");

        var notes = new List<string>(selection.Notes);
        if (total > issues.Count)
        {
            notes.Add($"SonarQube returns at most {IssuePage.SearchLimit:#,0} findings per query; {total - issues.Count} more exist – narrow with projects or severity.");
        }

        if (rule is null)
        {
            notes.Add($"Rule {ruleKey} not found on {session.Instance.Name} – check the key (sonar_findings_by_rule).");
        }

        var body = new JsonObject
        {
            ["instance"] = session.Instance.Name,
            ["branch"] = branch,
            ["pullRequest"] = pr,
            ["rule"] = rule is null ? new JsonObject { ["key"] = ruleKey } : new JsonObject
            {
                ["key"] = rule.Key,
                ["name"] = rule.Name,
                ["language"] = rule.Language,
                ["category"] = Output.Strings(rule.Impacts.Select(x => x.Category.ToString()).Distinct()),
                ["severity"] = rule.Severity,
                ["description"] = pageNo == 1 ? Truncate(rule.Description, MaxRuleDescription) : null,
            },
            ["page"] = pageNo,
            ["pages"] = pages.Count,
            ["totalFindings"] = issues.Count,
            ["findingsOnPage"] = onPage,
            ["remaining"] = remaining,
            ["files"] = Output.Array(files),
            ["notes"] = Output.Strings(notes),
        };
        return Output.Format(summary, body);
    }

    private static async Task<(List<SonarIssue> Issues, long Total)> LoadIssuesAsync(ToolInvocation inv, IReadOnlyList<IReadOnlyList<string>> chunks, IssueQuery query, string? singleProject)
    {
        var all = new List<SonarIssue>();
        long total = 0;
        foreach (var chunk in chunks)
        {
            for (var p = 1; p * IssuePage.MaxPageSize <= IssuePage.SearchLimit; p++)
            {
                var q = query with { Projects = chunk, Page = p };
                var page = singleProject is null
                    ? await inv.Sonar.Client.SearchIssuesAsync(q, inv.CancellationToken).ConfigureAwait(false)
                    : await Scope.OnBranchAsync(inv, singleProject, query.Branch, query.PullRequest, () => inv.Sonar.Client.SearchIssuesAsync(q, inv.CancellationToken)).ConfigureAwait(false);
                if (p == 1)
                {
                    total += page.Total;
                }

                all.AddRange(page.Issues);
                if (page.Issues.Count < IssuePage.MaxPageSize || p * IssuePage.MaxPageSize >= page.Total)
                {
                    break;
                }
            }
        }

        return (all, total);
    }

    /// <summary>
    /// Splits file groups into pages by an estimated size, so page boundaries are stable without
    /// fetching code. A file larger than one page is split by findings.
    /// </summary>
    internal static List<List<FileGroup>> Paginate(IReadOnlyList<FileGroup> groups, int budget, int context)
    {
        budget = Math.Max(5_000, budget);
        var pages = new List<List<FileGroup>>();
        var current = new List<FileGroup>();
        var used = 0;

        foreach (var group in groups)
        {
            foreach (var part in Split(group, budget, context))
            {
                var size = Estimate(part, context);
                if (current.Count > 0 && used + size > budget)
                {
                    pages.Add(current);
                    current = [];
                    used = 0;
                }

                current.Add(part);
                used += size;
            }
        }

        if (current.Count > 0)
        {
            pages.Add(current);
        }

        return pages;
    }

    private static IEnumerable<FileGroup> Split(FileGroup group, int budget, int context)
    {
        if (Estimate(group, context) <= budget)
        {
            yield return group;
            yield break;
        }

        var part = new List<SonarIssue>();
        foreach (var issue in group.Issues)
        {
            part.Add(issue);
            if (Estimate(group with { Issues = part }, context) > budget && part.Count > 1)
            {
                part.RemoveAt(part.Count - 1);
                yield return group with { Issues = part };
                part = [issue];
            }
        }

        if (part.Count > 0)
        {
            yield return group with { Issues = part };
        }
    }

    /// <summary>Characters a file group will take in the answer: findings plus code windows (~90 chars per line).</summary>
    internal static int Estimate(FileGroup g, int context)
    {
        var windows = CodeSnippets.Windows(g.Issues.Where(i => i.Line is > 0).Select(i => i.Line!.Value), context);
        var codeLines = windows.Sum(w => w.To - w.From + 1);
        return 80 + g.Path.Length + g.Issues.Sum(i => 90 + i.Message.Length) + codeLines * 90;
    }

    // ---- sonar_get_finding --------------------------------------------------------------------

    private static async Task<string> RunGetFindingAsync(ToolInvocation inv)
    {
        var session = inv.Sonar;
        var ct = inv.CancellationToken;
        var key = inv.Args.RequiredString("findingKey");
        var context = inv.Args.IntOr("contextLines", 10, 0, MaxContextLinesSingle);

        var page = await session.Client.SearchIssuesAsync(new IssueQuery { IssueKeys = [key], OnlyOpen = false, PageSize = 1, WithComments = true, WithTransitions = true }, ct).ConfigureAwait(false);
        var issue = (page.Issues.Count > 0 ? page.Issues[0] : null)
            ?? throw new ToolArgumentException($"Finding “{key}” not found on {session.Instance.Name} (or the token cannot browse its project).");

        var auth = await inv.Authorize([issue.Project]).ConfigureAwait(false);
        if (auth.Allowed.Count == 0)
        {
            var reason = (auth.Refused.Count > 0 ? auth.Refused[0].Reason : null) ?? "Tool blocked";
            throw new ToolRefusedException(reason + ".", reason.StartsWith("no access", StringComparison.Ordinal) ? "no access" : "blocked", Audit.AuditOutcome.Blocked);
        }

        inv.Projects = [issue.Project];
        inv.FindingCount = 1;

        var ruleTask = SafeRuleAsync(session, issue.Rule, ct);
        var changelogTask = session.Client.GetChangelogAsync(issue.Key, ct);
        var codeTask = issue.Line is > 0
            ? CodeSnippets.LoadAsync(session.Client, issue.Component, [issue.Line.Value], context, issue.Branch, issue.PullRequest, ct)
            : Task.FromResult("");
        var rule = await ruleTask.ConfigureAwait(false);
        var changelog = await changelogTask.ConfigureAwait(false);
        var code = await codeTask.ConfigureAwait(false);

        var summary = $"{issue.Severity} finding {issue.Key} in {issue.Project}/{issue.Path}" + (issue.Line is { } l ? $":{l}" : "") + $" – rule {issue.Rule}, status {issue.Status}";
        var body = new JsonObject
        {
            ["key"] = issue.Key,
            ["instance"] = session.Instance.Name,
            ["project"] = issue.Project,
            ["branch"] = issue.Branch,
            ["pullRequest"] = issue.PullRequest,
            ["path"] = issue.Path,
            ["line"] = issue.Line,
            ["endLine"] = issue.EndLine != issue.Line ? issue.EndLine : null,
            ["message"] = issue.Message,
            ["severity"] = issue.Severity,
            ["impacts"] = Output.Array(issue.Impacts.Select(x => (JsonNode?)new JsonObject { ["category"] = x.Category.ToString(), ["severity"] = x.Severity })),
            ["status"] = issue.Status,
            ["resolution"] = issue.Resolution,
            ["author"] = issue.Author,
            ["created"] = Output.Date(issue.CreationDate),
            ["updated"] = Output.Date(issue.UpdateDate),
            ["tags"] = Output.Strings(issue.Tags),
            ["transitions"] = Output.Strings(issue.Transitions),
            ["rule"] = new JsonObject
            {
                ["key"] = issue.Rule,
                ["name"] = rule?.Name,
                ["description"] = rule is null ? null : Truncate(rule.Description, MaxRuleDescription),
            },
            ["code"] = code,
            ["comments"] = Output.Array(issue.Comments.Select(c => (JsonNode?)new JsonObject { ["date"] = Output.Date(c.Date), ["user"] = c.User, ["text"] = c.Text })),
            ["changelog"] = Output.Array(changelog.Select(c => (JsonNode?)new JsonObject
            {
                ["date"] = Output.Date(c.Date),
                ["user"] = c.User,
                ["changes"] = Output.Strings(c.Diffs.Select(d => $"{d.Key}: {d.OldValue ?? "–"} → {d.NewValue ?? "–"}")),
            })),
        };
        return Output.Format(summary, body);
    }

    internal static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + " … (shortened)";
}

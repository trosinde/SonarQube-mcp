using System.Text.Json.Nodes;
using SonarMcp.Core.Audit;
using SonarMcp.Core.Ipc;
using SonarMcp.Core.Permissions;
using SonarMcp.Core.Sonar;
using SonarMcp.Core.Writes;

namespace SonarMcp.Core.Tools;

/// <summary>
/// sonar_comment and sonar_set_status: a selection (one finding, a list or a rule filter) is first
/// shown as a dry run with a preview ID (GET only); executing the preview writes exactly those
/// findings after the approval. All writing goes through <see cref="WriteEngine"/> and <see cref="SonarWriter"/>.
/// </summary>
internal static class WriteTools
{
    public const string CommentName = "sonar_comment";
    public const string SetStatusName = "sonar_set_status";
    public const string CommentPrefix = "[AI-assisted review] ";
    public const int MaxCommentLength = 4_000;
    public const int Listed = 10;

    private static readonly string[] SelectionArgs = ["findingKey", "findingKeys", "ruleKey"];
    private static readonly string[] NotWithPreview = ["findingKey", "findingKeys", "ruleKey", "projects", "severity", "category", "branch", "pullRequest", "action", "text", "comment", "dryRun"];

    public static readonly ToolDefinition Comment = new(
        CommentName,
        ToolGroup.Comments,
        "Adds a comment to findings in SonarQube; every comment starts with “[AI-assisted review] ”. Select exactly one of findingKey, findingKeys or ruleKey (+ projects, severity, category, branch). "
        + "Several findings: the first call is a dry run (nothing is written) that returns a previewId; call again with previewId only to write exactly those findings – the user may have to approve. "
        + "One findingKey is written at once unless dryRun=true.",
        Selection(Schema.Create().Str("text", "Comment text (required unless previewId is given). Markdown as SonarQube supports it.")).Build(),
        inv => RunAsync(inv, CommentName, WriteAction.Comment));

    public static readonly ToolDefinition SetStatus = new(
        SetStatusName,
        ToolGroup.Status,
        "Changes the status of findings in SonarQube: accept (won't fix before 10.4), false_positive or reopen, always with a comment that starts with “[AI-assisted review] ”. "
        + "Select exactly one of findingKey, findingKeys or ruleKey (+ projects, severity, category, branch); with ruleKey, accept and false_positive take open findings, reopen takes accepted and false-positive ones. "
        + "Several findings: the first call is a dry run (nothing is written) that returns a previewId; call again with previewId only to write exactly those findings – the user may have to approve. "
        + "One findingKey is written at once unless dryRun=true. Findings changed since the dry run are skipped.",
        Selection(Schema.Create()
            .Str("action", "accept, false_positive or reopen (required unless previewId is given).", false, "accept", "false_positive", "reopen")
            .Str("comment", "Why – stored as a comment on every finding (required unless previewId is given).")).Build(),
        inv => RunAsync(inv, SetStatusName, null));

    private static Schema Selection(Schema s) => s
        .Str("findingKey", "Key of one finding (from sonar_analyze_rule).")
        .StrArray("findingKeys", "Keys of several findings.")
        .Str("ruleKey", "All open findings of this rule, narrowed by projects, severity, category and branch.")
        .Instance()
        .Projects()
        .Severities()
        .Categories()
        .Branch()
        .Bool("dryRun", "Only show what would be written and return a previewId. Default: true for several findings, false for one findingKey.")
        .Str("previewId", "Execute this dry run. Give nothing else (instance at most): the preview fixes findings, action and text.");

    private static async Task<string> RunAsync(ToolInvocation inv, string tool, WriteAction? fixedAction)
    {
        var args = inv.Args;
        if (args.String("previewId") is { } previewId)
        {
            return await ExecutePreviewAsync(inv, tool, previewId).ConfigureAwait(false);
        }

        WriteAction action;
        string comment;
        if (fixedAction is { } a)
        {
            action = a;
            comment = Prefixed(args.RequiredString("text"), "text");
        }
        else
        {
            var raw = args.RequiredString("action");
            action = WriteActions.Parse(raw) is { } parsed and not WriteAction.Comment
                ? parsed
                : throw new ToolArgumentException($"Unknown action “{raw}”. Values: accept, false_positive, reopen.");
            comment = Prefixed(args.RequiredString("comment"), "comment");
        }

        if (SelectionArgs.Count(args.Has) != 1)
        {
            throw new ToolArgumentException("Give exactly one of findingKey, findingKeys or ruleKey.");
        }

        inv.WriteStep = WriteStep.DryRun;
        var (preview, notes) = await BuildPreviewAsync(inv, tool, action, comment).ConfigureAwait(false);
        var single = args.Has("findingKey");
        var dryRun = args.Has("dryRun") ? args.Bool("dryRun") : !single;
        if (dryRun || preview.Findings.Count == 0)
        {
            return DryRunAnswer(inv, tool, preview, notes);
        }

        return await ExecuteAsync(inv, tool, preview, fromPreview: false, notes).ConfigureAwait(false);
    }

    /// <summary>Prefix «[AI-assisted review] » unless the text already starts with it.</summary>
    internal static string Prefixed(string text, string parameter)
    {
        var t = text.Trim();
        if (!t.StartsWith(CommentPrefix.TrimEnd(), StringComparison.OrdinalIgnoreCase))
        {
            t = CommentPrefix + t;
        }

        return t.Length <= MaxCommentLength ? t : throw new ToolArgumentException($"Parameter “{parameter}” is too long ({t.Length} characters, at most {MaxCommentLength}).");
    }

    // ---- dry run -----------------------------------------------------------------------------

    private static async Task<(WritePreview Preview, List<string> Notes)> BuildPreviewAsync(ToolInvocation inv, string tool, WriteAction action, string comment)
    {
        var session = inv.Sonar;
        var ct = inv.CancellationToken;
        var limit = Math.Max(1, session.Settings.MaxWriteFindings);
        var (branch, pr) = Scope.Branch(inv);
        var notes = new List<string>();
        List<SonarIssue> found;
        string? rule = null;

        if (inv.Args.Has("ruleKey"))
        {
            rule = inv.Args.RequiredString("ruleKey");
            found = await ByRuleAsync(inv, rule, action, branch, pr, limit, notes).ConfigureAwait(false);
        }
        else
        {
            var keys = inv.Args.Has("findingKey") ? [inv.Args.RequiredString("findingKey")] : inv.Args.StringList("findingKeys");
            if (keys.Count == 0)
            {
                throw new ToolArgumentException("Parameter “findingKeys” is empty.");
            }

            if (keys.Count > limit)
            {
                throw new ToolArgumentException(LimitText(keys.Count, limit));
            }

            var read = await new WriteEngine(session.Client, NoWriter.Instance).ReadAsync(keys, branch, pr, ct).ConfigureAwait(false);
            var missing = keys.Where(k => !read.ContainsKey(k)).ToList();
            if (read.Count == 0)
            {
                throw new ToolArgumentException($"Finding{(keys.Count == 1 ? "" : "s")} {string.Join(", ", keys.Take(10))} not found on {session.Instance.Name}"
                    + (branch is null && pr is null ? " – findings on a branch or pull request need “branch” or “pullRequest”." : "."));
            }

            if (missing.Count > 0)
            {
                notes.Add($"Not found: {string.Join(", ", missing.Take(20))}{(missing.Count > 20 ? $" +{missing.Count - 20}" : "")}.");
            }

            var projects = read.Values.Select(i => i.Project).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var auth = await inv.AuthorizeWrite(projects, null).ConfigureAwait(false);
            if (auth.Allowed.Count == 0)
            {
                throw new ToolRefusedException(string.Join("; ", auth.Refused.Select(r => r.Reason)) + ".", "blocked", AuditOutcome.Blocked);
            }

            notes.AddRange(RefusalNotes(auth.Refused));
            found = keys.Where(read.ContainsKey).Select(k => read[k]).Where(i => auth.Allowed.Contains(i.Project, StringComparer.OrdinalIgnoreCase)).ToList();
        }

        found = found.DistinctBy(i => i.Key).ToList();
        inv.Projects = found.Select(i => i.Project).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var now = inv.Time.GetUtcNow();
        var preview = new WritePreview
        {
            Id = PreviewStore.NewId(),
            Tool = tool,
            Action = action,
            Comment = comment,
            InstanceId = session.Instance.Id,
            InstanceName = session.Instance.Name,
            Branch = branch,
            PullRequest = pr,
            Rule = rule,
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(Math.Max(1, session.Settings.PreviewMinutes)),
            Findings = found.Select(PreviewFinding.From).ToList(),
        };
        return (preview, notes);
    }

    private static async Task<List<SonarIssue>> ByRuleAsync(ToolInvocation inv, string rule, WriteAction action, string? branch, string? pr, int limit, List<string> notes)
    {
        var ct = inv.CancellationToken;
        var severities = Scope.Severities(inv);
        var categories = Scope.Categories(inv);
        var selection = await Scope.ProjectsAsync(inv, authorize: list => inv.AuthorizeWrite(list, null)).ConfigureAwait(false);
        notes.AddRange(CollapseNotes(selection.Notes));
        if ((branch is not null || pr is not null) && selection.Projects.Count != 1)
        {
            throw new ToolArgumentException("“branch” and “pullRequest” need exactly one project in “projects”.");
        }

        if (branch is not null || pr is not null)
        {
            await Scope.EnsureRefAsync(inv, selection.Projects[0].Key, branch, pr).ConfigureAwait(false);
        }

        IReadOnlyList<IReadOnlyList<string>> chunks = selection.IsAll && branch is null && pr is null
            ? [[]]
            : selection.Projects.Select(p => p.Key).Chunk(FindingTools.ProjectChunk).Select(c => (IReadOnlyList<string>)c).ToList();
        var allowed = selection.Projects.Select(p => p.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var query = new IssueQuery
        {
            Rules = [rule],
            Severities = severities,
            Categories = categories,
            Branch = branch,
            PullRequest = pr,
            OnlyOpen = action != WriteAction.Reopen,
            OnlyResolvedByUser = action == WriteAction.Reopen,
            WithTransitions = true,
            SortByFileLine = true,
            PageSize = IssuePage.MaxPageSize,
        };

        var first = await Task.WhenAll(chunks.Select(c => inv.Sonar.Client.SearchIssuesAsync(query with { Projects = c }, ct))).ConfigureAwait(false);
        var total = first.Sum(p => p.Total);
        if (total > limit)
        {
            throw new ToolArgumentException(LimitText(total, limit));
        }

        var result = new List<SonarIssue>();
        for (var c = 0; c < chunks.Count; c++)
        {
            result.AddRange(first[c].Issues);
            var pages = (int)Math.Ceiling(first[c].Total / (double)IssuePage.MaxPageSize);
            for (var page = 2; page <= pages; page++)
            {
                var next = await inv.Sonar.Client.SearchIssuesAsync(query with { Projects = chunks[c], Page = page }, ct).ConfigureAwait(false);
                result.AddRange(next.Issues);
            }
        }

        return result.Where(i => allowed.Contains(i.Project)).ToList();
    }

    private static string LimitText(long count, int limit) =>
        $"{count} findings match – more than the limit of {limit} per job. Narrow the filter (projects, severity, branch).";

    private static IEnumerable<string> RefusalNotes(IReadOnlyList<(string Project, string Reason)> refused) =>
        CollapseNotes(refused.Select(r => $"{r.Project}: {r.Reason}").ToList());

    /// <summary>Keeps answers short when many projects are blocked (most have the write switch off).</summary>
    private static IEnumerable<string> CollapseNotes(IReadOnlyList<string> notes) =>
        notes.Count <= 5 ? notes : [.. notes.Take(5), $"… {notes.Count - 5} more projects left out (blocked or write switch off)."];

    private static string DryRunAnswer(ToolInvocation inv, string tool, WritePreview p, List<string> notes)
    {
        var caps = inv.Capabilities;
        inv.FindingCount = p.Findings.Count;
        if (p.Findings.Count == 0)
        {
            return Output.Format("Nothing to change: no finding matches.", new JsonObject
            {
                ["dryRun"] = true,
                ["action"] = p.Action.Name(),
                ["instance"] = p.InstanceName,
                ["branch"] = p.Branch,
                ["pullRequest"] = p.PullRequest,
                ["rule"] = p.Rule,
                ["count"] = 0,
                ["notes"] = Output.Strings(notes),
            });
        }

        inv.Previews.Add(p);
        inv.PreviewId = p.Id;
        var definition = ToolCatalog.Find(tool)!;
        var mode = p.Projects.Select(pr => PermissionEvaluator.Evaluate(definition, inv.Sonar.Instance, pr, inv.Permissions).Mode).Max();
        var projects = new JsonObject();
        foreach (var g in p.Findings.GroupBy(f => f.Project).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal))
        {
            projects[g.Key] = g.Count();
        }

        var bySeverity = new JsonObject();
        foreach (var g in p.Findings.GroupBy(f => f.Severity ?? "UNKNOWN").OrderBy(g => caps.Rank(g.Key)))
        {
            bySeverity[g.Key] = g.Count();
        }

        var summary = $"Preview {p.Id} · nothing changed. Would {p.Action.Phrase(p.Findings.Count, Where(p.Projects))}.";
        return Output.Format(summary, new JsonObject
        {
            ["dryRun"] = true,
            ["previewId"] = p.Id,
            ["validUntil"] = Output.Date(p.ExpiresAt),
            ["action"] = p.Action.Name(),
            ["transition"] = caps.TransitionFor(p.Action),
            ["instance"] = p.InstanceName,
            ["branch"] = p.Branch,
            ["pullRequest"] = p.PullRequest,
            ["rule"] = p.Rule,
            ["count"] = p.Findings.Count,
            ["limit"] = inv.Sonar.Settings.MaxWriteFindings,
            ["projects"] = projects,
            ["bySeverity"] = bySeverity,
            ["first"] = Output.Array(Ordered(p.Findings, caps).Take(Listed).Select(f => (JsonNode?)new JsonObject
            {
                ["key"] = f.Key,
                ["project"] = p.Projects.Count > 1 ? f.Project : null,
                ["file"] = f.Path,
                ["line"] = f.Line,
                ["severity"] = f.Severity,
                ["status"] = f.Status,
            })),
            ["mode"] = mode.ToString(),
            ["alreadyInTargetStatus"] = p.Action == WriteAction.Comment ? null : p.Findings.Count(f => p.Action.IsInTarget(f.Status, f.Resolution)),
            ["next"] = $"To write, call {tool} with previewId=\"{p.Id}\" and nothing else" + (mode == PermissionMode.Ask ? " – the user is asked to approve." : "."),
            ["notes"] = Output.Strings(notes),
        });
    }

    private static IEnumerable<PreviewFinding> Ordered(IEnumerable<PreviewFinding> findings, ServerCapabilities caps) =>
        findings.OrderBy(f => caps.Rank(f.Severity ?? "")).ThenBy(f => f.Project, StringComparer.Ordinal).ThenBy(f => f.Path, StringComparer.Ordinal).ThenBy(f => f.Line ?? 0);

    private static string Where(IReadOnlyList<string> projects) =>
        projects.Count <= 3 ? string.Join(", ", projects) : $"{projects.Count} projects";

    // ---- execute -----------------------------------------------------------------------------

    private static async Task<string> ExecutePreviewAsync(ToolInvocation inv, string tool, string previewId)
    {
        if (NotWithPreview.FirstOrDefault(inv.Args.Has) is { } extra)
        {
            throw new ToolArgumentException($"With “previewId” give nothing else (got “{extra}”) – the preview fixes findings, action and text. For a different selection make a new dry run.");
        }

        inv.WriteStep = WriteStep.Execute;
        inv.PreviewId = previewId;
        var peek = inv.Previews.Peek(previewId);
        if (peek is not null && peek.Tool != tool)
        {
            throw new ToolArgumentException($"Preview {previewId} was made by {peek.Tool} – execute it with {peek.Tool}.");
        }

        if (peek is not null && peek.InstanceId != inv.Sonar.Instance.Id)
        {
            throw new ToolArgumentException($"Preview {previewId} belongs to instance {peek.InstanceName}.");
        }

        var preview = inv.Previews.Take(previewId)
            ?? throw new ToolArgumentException($"Preview {previewId} unknown or expired – make a new dry run.");
        return await ExecuteAsync(inv, tool, preview, fromPreview: true, []).ConfigureAwait(false);
    }

    private static async Task<string> ExecuteAsync(ToolInvocation inv, string tool, WritePreview p, bool fromPreview, List<string> notes)
    {
        var session = inv.Sonar;
        var ct = inv.CancellationToken;
        var caps = session.Capabilities;
        var writer = session.Writer ?? throw new InvalidOperationException("This session cannot write.");
        var engine = new WriteEngine(session.Client, writer);
        var definition = ToolCatalog.Find(tool)!;
        inv.WriteStep = WriteStep.Execute;
        inv.Projects = p.Projects;
        inv.FindingCount = p.Findings.Count;

        int? changedSince = null;
        var needsApproval = p.Projects.Any(pr => PermissionEvaluator.Evaluate(definition, session.Instance, pr, inv.Permissions).Mode == PermissionMode.Ask);
        if (fromPreview && needsApproval)
        {
            var current = await engine.ReadAsync(p.Findings.Select(f => f.Key).ToList(), p.Branch, p.PullRequest, ct).ConfigureAwait(false);
            changedSince = p.Findings.Count(f => !current.TryGetValue(f.Key, out var now) || now.UpdateDate != f.UpdateDate);
        }

        var approval = new WriteApproval
        {
            Action = p.Action.Name(),
            ButtonText = ButtonText(p.Action, p.Findings.Count),
            Count = p.Findings.Count,
            Branch = p.Branch,
            PullRequest = p.PullRequest,
            Rule = p.Rule,
            PreviewId = fromPreview ? p.Id : null,
            PreviewAt = fromPreview ? p.CreatedAt : null,
            ChangedSince = changedSince,
            Comment = p.Comment,
            First = Ordered(p.Findings, caps).Take(Listed).Select(f => new ApprovalFinding(f.Key, f.Path, f.Line, f.Severity, f.Status)).ToList(),
        };
        var auth = await inv.AuthorizeWrite(p.Projects, approval).ConfigureAwait(false);
        if (auth.Allowed.Count == 0)
        {
            throw new ToolRefusedException(string.Join("; ", auth.Refused.Select(r => r.Reason)) + ".", "blocked", AuditOutcome.Blocked);
        }

        var refused = auth.Refused.ToDictionary(r => r.Project, r => r.Reason, StringComparer.OrdinalIgnoreCase);
        var targets = p.Findings.Where(f => !refused.ContainsKey(f.Project))
            .Select(f => new WriteTarget(f.Key, f.Project, fromPreview ? f.UpdateDate : null))
            .ToList();
        var written = await engine.ExecuteAsync(targets, p.Action, p.Comment, p.Branch, p.PullRequest, ct).ConfigureAwait(false);
        var byKey = written.ToDictionary(r => r.Key, StringComparer.Ordinal);
        var results = p.Findings.Select(f => byKey.TryGetValue(f.Key, out var r) ? r : new JobFinding(f.Key, f.Project, WriteResult.Skipped, refused[f.Project], f.Status, f.Resolution)).ToList();

        var job = new WriteJob
        {
            JobId = JobStore.NewId(),
            Time = inv.Time.GetUtcNow(),
            Client = inv.Client,
            Tool = tool,
            Step = WriteStep.Execute,
            InstanceId = session.Instance.Id,
            Instance = session.Instance.Name,
            Branch = p.Branch,
            PullRequest = p.PullRequest,
            Action = p.Action.Name(),
            Transition = caps.TransitionFor(p.Action),
            PreviewId = fromPreview ? p.Id : null,
            Rule = p.Rule,
            Findings = results,
        };
        inv.Jobs?.Save(job);
        inv.JobId = job.JobId;
        inv.WriteCounts = (job.Done, job.Skipped, job.Failed);

        var summary = $"{p.Action.Name()} {(p.Findings.Count == 1 ? "1 finding" : $"{p.Findings.Count} findings")} in {Where(p.Projects)}: "
            + $"{job.Done} done, {job.Skipped} skipped, {job.Failed} failed (job {job.JobId})";
        return Output.Format(summary, new JsonObject
        {
            ["jobId"] = job.JobId,
            ["previewId"] = job.PreviewId,
            ["action"] = job.Action,
            ["transition"] = job.Transition,
            ["instance"] = job.Instance,
            ["branch"] = job.Branch,
            ["pullRequest"] = job.PullRequest,
            ["done"] = Output.Strings(results.Where(r => r.Result == WriteResult.Done).Select(r => r.Key)),
            ["skipped"] = Output.Array(results.Where(r => r.Result == WriteResult.Skipped).Select(r => (JsonNode?)new JsonObject { ["key"] = r.Key, ["reason"] = r.Reason })),
            ["failed"] = Output.Array(results.Where(r => r.Result == WriteResult.Failed).Select(r => (JsonNode?)new JsonObject { ["key"] = r.Key, ["reason"] = r.Reason })),
            ["undo"] = job.CanUndo ? "The user can undo this job in SonarQube MCP Manager (Log)." : null,
            ["notes"] = Output.Strings(notes),
        });
    }

    internal static string ButtonText(WriteAction action, int count) => action switch
    {
        WriteAction.Comment => $"comment on {count}",
        WriteAction.FalsePositive => $"false positive {count}",
        _ => $"{action.Name()} {count}",
    };

    /// <summary>Stand-in for reading with <see cref="WriteEngine.ReadAsync"/> during a dry run: refuses every write.</summary>
    private sealed class NoWriter : ISonarWriter
    {
        public static readonly NoWriter Instance = new();

        public Task AddCommentAsync(string issueKey, string text, CancellationToken ct) => throw new InvalidOperationException("Dry run.");

        public Task DoTransitionAsync(string issueKey, string transition, CancellationToken ct) => throw new InvalidOperationException("Dry run.");

        public Task<BulkChangeResult> BulkChangeAsync(IReadOnlyList<string> issueKeys, string? transition, string? comment, CancellationToken ct) => throw new InvalidOperationException("Dry run.");
    }
}

using System.Text.Json.Nodes;
using SonarMcp.Core.Sonar;

namespace SonarMcp.Core.Tools;

internal static class OverviewTools
{
    public static readonly ToolDefinition Overview = new(
        "sonar_overview",
        ToolGroup.Overview,
        "Start here. Severity × category matrix of open findings per project plus the total over all projects, with analysis date. "
        + "Numbers only, no single findings; served from a 5-minute cache. Next step: sonar_findings_by_rule for the interesting cells.",
        Schema.Create()
            .Instance()
            .Projects()
            .Branch()
            .StrArray("branches", "“main” (default), “all” (matrix per branch, newest first, up to 20 per project) or a list of branch names.")
            .Build(),
        RunOverviewAsync);

    public static readonly ToolDefinition ListBranches = new(
        "sonar_list_branches",
        ToolGroup.Overview,
        "Branches per project: main branch, last analysis, quality gate, whether it is kept from automatic deletion; "
        + "with includePullRequests also open pull requests with source and target branch. SonarQube deletes inactive branches after a while.",
        Schema.Create()
            .Instance()
            .Projects()
            .Bool("includePullRequests", "Also list pull requests.")
            .Build(),
        RunListBranchesAsync);

    private static async Task<string> RunOverviewAsync(ToolInvocation inv)
    {
        var session = inv.Sonar;
        var caps = session.Capabilities;
        var ct = inv.CancellationToken;
        var (branch, pr) = Scope.Branch(inv);
        var branchMode = inv.Args.StringList("branches");
        if ((branch is not null || pr is not null) && branchMode.Count > 0)
        {
            throw new ToolArgumentException("Give either “branch”/“pullRequest” or “branches”, not both.");
        }

        var all = branchMode.Count == 1 && branchMode[0].Equals("all", StringComparison.OrdinalIgnoreCase);
        var named = branchMode.Count > 0 && !all && !(branchMode.Count == 1 && branchMode[0].Equals("main", StringComparison.OrdinalIgnoreCase))
            ? branchMode : null;

        var selection = await Scope.ProjectsAsync(inv).ConfigureAwait(false);
        var notes = new List<string>(selection.Notes);

        var rows = await Task.WhenAll(selection.Projects.Select(async p =>
        {
            var row = new JsonObject { ["key"] = p.Key, ["name"] = p.Name == p.Key ? null : p.Name };
            if (all || named is not null)
            {
                var branches = await session.BranchesAsync(p.Key, ct).ConfigureAwait(false);
                var pick = all
                    ? branches.OrderByDescending(b => b.IsMain).ThenByDescending(b => b.AnalysisDate).Take(session.Settings.MaxBranchesPerProject).ToList()
                    : branches.Where(b => named!.Contains(b.Name, StringComparer.OrdinalIgnoreCase)).ToList();
                if (named is not null)
                {
                    foreach (var missing in named.Where(n => !branches.Any(b => b.Name.Equals(n, StringComparison.OrdinalIgnoreCase))))
                    {
                        row["note"] = $"branch {missing} not found; branches: {string.Join(", ", branches.Select(b => b.Name))}";
                    }
                }

                row["branchCount"] = branches.Count;
                var list = new JsonArray();
                ProjectMatrix? main = null;
                foreach (var b in pick)
                {
                    if (b.AnalysisDate is null)
                    {
                        list.Add(new JsonObject { ["name"] = b.Name, ["main"] = b.IsMain ? true : null, ["note"] = "not analysed yet" });
                        continue;
                    }

                    var m = await session.MatrixAsync(p.Key, b.IsMain ? null : b.Name, null, ct).ConfigureAwait(false);
                    if (b.IsMain)
                    {
                        main = m;
                    }

                    list.Add(new JsonObject
                    {
                        ["name"] = b.Name,
                        ["main"] = b.IsMain ? true : null,
                        ["analysis"] = Output.Date(b.AnalysisDate),
                        ["matrix"] = MatrixJson(m, caps),
                        ["total"] = m.Total,
                    });
                }

                if (all && branches.Count > pick.Count)
                {
                    row["note"] = $"{branches.Count - pick.Count} older branches not shown (limit {session.Settings.MaxBranchesPerProject})";
                }

                row["branches"] = list;
                return (row, main);
            }

            if (p.LastAnalysis is null && branch is null && pr is null)
            {
                row["note"] = "not analysed yet";
                return (row, (ProjectMatrix?)null);
            }

            await Scope.EnsureRefAsync(inv, p.Key, branch, pr).ConfigureAwait(false);
            var matrix = await Scope.OnBranchAsync(inv, p.Key, branch, pr, () => session.MatrixAsync(p.Key, branch, pr, ct)).ConfigureAwait(false);
            row["analysis"] = Output.Date(p.LastAnalysis);
            row["matrix"] = MatrixJson(matrix, caps);
            row["total"] = matrix.Total;
            return (row, (ProjectMatrix?)matrix);
        })).ConfigureAwait(false);

        var matrices = rows.Select(r => r.Item2).Where(m => m is not null).Select(m => m!).ToList();
        var totals = Sum(matrices);
        var grand = totals.Values.Sum(r => r.Values.Sum());
        inv.FindingCount = grand;

        var worst = caps.Severities.FirstOrDefault(s => Categories.All.Any(c => totals[c].GetValueOrDefault(s) > 0));
        var summary = $"{Output.Count(selection.Projects.Count, "project")}, {Output.Count(grand, "open finding")}"
            + (worst is null ? "" : "; most severe: " + string.Join(", ", Categories.All.Where(c => totals[c].GetValueOrDefault(worst) > 0).Select(c => $"{c} × {worst} {totals[c][worst]}")))
            + (branch is not null ? $" (branch {branch})" : pr is not null ? $" (pull request {pr})" : all || named is not null ? " (main branches in total)" : "");

        if (matrices.Count > 0 && caps.Model == SeverityModel.Mqr)
        {
            // Legacy servers have one type per issue; only impacts can span categories.
            notes.Add("An issue with impacts in two categories counts in both rows.");
        }

        var body = new JsonObject
        {
            ["instance"] = session.Instance.Name,
            ["severityModel"] = caps.ModelName,
            ["severities"] = Output.Strings(caps.Severities),
            ["branch"] = branch ?? (pr is null && !all && named is null ? "main" : null),
            ["pullRequest"] = pr,
            ["total"] = MatrixJson(totals, caps),
            ["totalFindings"] = grand,
            ["projects"] = Output.Array(rows.OrderByDescending(r => r.Item2?.Total ?? -1).Select(r => (JsonNode?)r.row)),
            ["notes"] = Output.Strings(notes),
        };
        return Output.Format(summary, body);
    }

    private static async Task<string> RunListBranchesAsync(ToolInvocation inv)
    {
        var session = inv.Sonar;
        var ct = inv.CancellationToken;
        var withPrs = inv.Args.Bool("includePullRequests");
        var selection = await Scope.ProjectsAsync(inv).ConfigureAwait(false);

        var rows = await Task.WhenAll(selection.Projects.Select(async p =>
        {
            var branchesTask = session.BranchesAsync(p.Key, ct);
            var prsTask = withPrs ? ListPrsAsync(session, p.Key, ct) : Task.FromResult<(IReadOnlyList<PullRequestInfo>, string?)>(([], null));
            var branches = await branchesTask.ConfigureAwait(false);
            var (prs, prNote) = await prsTask.ConfigureAwait(false);
            return (JsonNode)new JsonObject
            {
                ["key"] = p.Key,
                ["branchCount"] = branches.Count,
                ["main"] = branches.FirstOrDefault(b => b.IsMain)?.Name,
                ["branches"] = Output.Array(branches.OrderByDescending(b => b.IsMain).ThenByDescending(b => b.AnalysisDate).Select(b => (JsonNode?)new JsonObject
                {
                    ["name"] = b.Name,
                    ["main"] = b.IsMain ? true : null,
                    ["type"] = b.Type is null or "BRANCH" ? null : b.Type,
                    ["analysis"] = Output.Date(b.AnalysisDate),
                    ["qualityGate"] = b.QualityGate,
                    ["keep"] = b.ExcludedFromPurge == true && !b.IsMain ? true : null,
                })),
                ["pullRequests"] = Output.Array(prs.Select(x => (JsonNode?)new JsonObject
                {
                    ["key"] = x.Key,
                    ["title"] = x.Title,
                    ["branch"] = x.Branch,
                    ["base"] = x.Base,
                    ["qualityGate"] = x.QualityGate,
                    ["analysis"] = Output.Date(x.AnalysisDate),
                })),
                ["note"] = prNote,
            };
        })).ConfigureAwait(false);

        var branchTotal = rows.Sum(r => r!["branchCount"]!.GetValue<int>());
        var summary = $"{Output.Count(selection.Projects.Count, "project")}, {Output.Count(branchTotal, "branch", "branches")}";
        return Output.Format(summary, new JsonObject
        {
            ["instance"] = session.Instance.Name,
            ["projects"] = Output.Array(rows),
            ["notes"] = Output.Strings(selection.Notes),
        });
    }

    private static async Task<(IReadOnlyList<PullRequestInfo>, string?)> ListPrsAsync(SonarSession session, string project, CancellationToken ct)
    {
        try
        {
            return (await session.Client.ListPullRequestsAsync(project, ct).ConfigureAwait(false), null);
        }
        catch (SonarApiException ex) when (ex.Kind is SonarErrorKind.NotFound or SonarErrorKind.BadRequest)
        {
            return ([], "pull requests not available on this edition");
        }
    }

    internal static Dictionary<Category, Dictionary<string, long>> Sum(IEnumerable<ProjectMatrix> matrices)
    {
        var totals = Categories.All.ToDictionary(c => c, _ => new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase));
        foreach (var m in matrices)
        {
            foreach (var (cat, row) in m.Cells)
            {
                foreach (var (sev, n) in row)
                {
                    totals[cat][sev] = totals[cat].GetValueOrDefault(sev) + n;
                }
            }
        }

        return totals;
    }

    internal static JsonObject MatrixJson(ProjectMatrix m, ServerCapabilities caps) =>
        MatrixJson(m.Cells.ToDictionary(kv => kv.Key, kv => kv.Value.ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase)), caps);

    /// <summary>{"Security":{"HIGH":2,"total":3},…}; zero cells are left out, severities in fixed order.</summary>
    internal static JsonObject MatrixJson(IReadOnlyDictionary<Category, Dictionary<string, long>> cells, ServerCapabilities caps)
    {
        var o = new JsonObject();
        foreach (var c in Categories.All)
        {
            var row = new JsonObject();
            var data = cells.TryGetValue(c, out var r) ? r : [];
            foreach (var s in caps.Severities.Concat(data.Keys.Where(k => !caps.Severities.Contains(k, StringComparer.OrdinalIgnoreCase))))
            {
                if (data.GetValueOrDefault(s) is var n and > 0)
                {
                    row[s] = n;
                }
            }

            row["total"] = data.Values.Sum();
            o[c.ToString()] = row;
        }

        return o;
    }
}

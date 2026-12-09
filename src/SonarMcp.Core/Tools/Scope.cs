using SonarMcp.Core.Audit;
using SonarMcp.Core.Sonar;

namespace SonarMcp.Core.Tools;

/// <summary>Resolves the "projects" and branch arguments and applies the permissions per project.</summary>
internal static class Scope
{
    public sealed record Selection(IReadOnlyList<SonarProject> Projects, IReadOnlyList<string> Notes, bool IsAll);

    public static async Task<Selection> ProjectsAsync(ToolInvocation inv, string argument = "projects", Func<IReadOnlyList<string>, Task<ProjectAuthorization>>? authorize = null)
    {
        authorize ??= inv.Authorize;
        var requested = inv.Args.StringList(argument);
        var session = inv.Sonar;
        var notes = new List<string>();
        var refused = new List<(string Project, string Reason)>();

        foreach (var hidden in requested.Where(r => session.Instance.IsHidden(r)))
        {
            refused.Add((hidden, $"no access – {hidden} is marked not visible"));
        }

        var visible = await session.ProjectsAsync(inv.CancellationToken).ConfigureAwait(false);
        List<SonarProject> chosen;
        var isAll = false;
        if (requested.Count == 0)
        {
            chosen = [.. visible];
            isAll = true;
        }
        else
        {
            chosen = [];
            var unknown = new List<string>();
            foreach (var r in requested.Where(r => !session.Instance.IsHidden(r)))
            {
                var exact = visible.Where(p => p.Key.Equals(r, StringComparison.OrdinalIgnoreCase) || p.Name.Equals(r, StringComparison.OrdinalIgnoreCase)).ToList();
                var matches = exact.Count > 0 ? exact
                    : requested.Count == 1 ? visible.Where(p => p.Key.Contains(r, StringComparison.OrdinalIgnoreCase) || p.Name.Contains(r, StringComparison.OrdinalIgnoreCase)).ToList()
                    : [];
                if (matches.Count == 0)
                {
                    unknown.Add(r);
                }

                chosen.AddRange(matches.Where(m => !chosen.Contains(m)));
            }

            if (unknown.Count > 0)
            {
                var hint = visible.Count == 0 ? "The token can browse no project." : $"Known projects (first 30): {string.Join(", ", visible.Take(30).Select(p => p.Key))}.";
                if (chosen.Count == 0 && refused.Count == 0)
                {
                    throw new ToolArgumentException($"Unknown project “{string.Join("”, “", unknown)}” on {session.Instance.Name}. {hint}");
                }

                notes.Add($"Unknown project(s) left out: {string.Join(", ", unknown)}.");
            }
        }

        var auth = chosen.Count == 0 ? new ProjectAuthorization([], []) : await authorize(chosen.Select(p => p.Key).ToList()).ConfigureAwait(false);
        refused.AddRange(auth.Refused);
        notes.AddRange(refused.Select(r => $"{r.Project}: {r.Reason}"));
        var allowed = chosen.Where(p => auth.Allowed.Contains(p.Key, StringComparer.OrdinalIgnoreCase)).ToList();
        if (allowed.Count == 0)
        {
            if (refused.Count > 0)
            {
                throw new ToolRefusedException(string.Join("; ", refused.Select(r => r.Reason)) + ".", refused.Any(r => r.Reason.StartsWith("no access", StringComparison.Ordinal)) ? "no access" : "blocked", AuditOutcome.Blocked);
            }

            throw new ToolArgumentException(visible.Count == 0
                ? $"The token for {session.Instance.Name} can browse no project – check the token's user permissions in SonarQube."
                : "No project selected.");
        }

        inv.Projects = allowed.Select(p => p.Key).ToList();
        return new Selection(allowed, notes, isAll && refused.Count == 0);
    }

    /// <summary>branch / pullRequest arguments; both at once is an error.</summary>
    public static (string? Branch, string? PullRequest) Branch(ToolInvocation inv)
    {
        var branch = inv.Args.String("branch");
        var pr = inv.Args.String("pullRequest");
        if (branch is not null && pr is not null)
        {
            throw new ToolArgumentException("Give either “branch” or “pullRequest”, not both.");
        }

        return (branch, pr);
    }

    /// <summary>
    /// Current SonarQube versions answer an unknown branch or pull request with empty results or a
    /// misleading 400 instead of 404, so the reference is checked against the project's own lists first.
    /// </summary>
    public static async Task EnsureRefAsync(ToolInvocation inv, string project, string? branch, string? pullRequest)
    {
        try
        {
            if (pullRequest is not null)
            {
                var prs = await inv.Sonar.Client.ListPullRequestsAsync(project, inv.CancellationToken).ConfigureAwait(false);
                if (!prs.Any(p => p.Key == pullRequest))
                {
                    throw new ToolArgumentException($"Pull request “{pullRequest}” not found in {project} – see sonar_list_branches with includePullRequests.");
                }
            }
            else if (branch is not null)
            {
                var branches = await inv.Sonar.BranchesAsync(project, inv.CancellationToken).ConfigureAwait(false);
                if (!branches.Any(b => b.Name == branch))
                {
                    throw new ToolArgumentException($"Branch “{branch}” not found in {project}. Branches: {string.Join(", ", branches.Select(b => b.Name))}.");
                }
            }
        }
        catch (SonarApiException)
        {
            // The lists are unavailable: let the real request report the problem.
        }
    }

    /// <summary>Turns "branch not found" into a list of the project's branches.</summary>
    public static async Task<T> OnBranchAsync<T>(ToolInvocation inv, string project, string? branch, string? pullRequest, Func<Task<T>> call)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (SonarApiException ex) when (ex.Kind == SonarErrorKind.NotFound && (branch is not null || pullRequest is not null))
        {
            if (pullRequest is not null)
            {
                throw new ToolArgumentException($"Pull request “{pullRequest}” not found in {project} – see sonar_list_branches with includePullRequests.");
            }

            IReadOnlyList<BranchInfo> branches;
            try
            {
                branches = await inv.Sonar.BranchesAsync(project, inv.CancellationToken).ConfigureAwait(false);
            }
            catch (SonarApiException)
            {
                throw new ToolArgumentException($"Branch “{branch}” not found in {project}.");
            }

            throw new ToolArgumentException($"Branch “{branch}” not found in {project}. Branches: {string.Join(", ", branches.Select(b => b.Name))}.");
        }
    }

    /// <summary>Severity filter normalised to the instance's model.</summary>
    public static IReadOnlyList<string> Severities(ToolInvocation inv)
    {
        var caps = inv.Capabilities;
        var result = new List<string>();
        foreach (var s in inv.Args.StringList("severity"))
        {
            result.Add(caps.NormalizeSeverity(s)
                ?? throw new ToolArgumentException($"Severity “{s}” does not exist on {inv.Sonar.Instance.Name} (SonarQube {caps.Version}, model {caps.ModelName}). Values: {string.Join(", ", caps.Severities)}."));
        }

        return result;
    }

    public static IReadOnlyList<Category> Categories(ToolInvocation inv) =>
        inv.Args.StringList("category")
            .Select(c => Sonar.Categories.Parse(c) ?? throw new ToolArgumentException($"Unknown category “{c}”. Values: Security, Reliability, Maintainability."))
            .Distinct()
            .ToList();
}

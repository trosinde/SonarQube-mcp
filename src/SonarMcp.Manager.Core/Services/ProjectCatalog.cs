using SonarMcp.Core.Instances;
using SonarMcp.Core.Sonar;

namespace SonarMcp.Manager.Core.Services;

/// <summary>Open findings of one project: Blocker + High (Critical on legacy servers) and all.</summary>
public sealed record ProjectCounts(long Critical, long Total);

/// <summary>
/// Reads projects, branches and counts from SonarQube for the Manager pages. GET only; counts come
/// from facets with ps=1, never from finding lists. Keeps the project list per instance in memory.
/// </summary>
public sealed class ProjectCatalog(InstanceStore store, ISonarSessionFactory sessions)
{
    /// <summary>Projects per request for the project facet (as in sonar_findings_by_rule).</summary>
    public const int Chunk = 50;

    private readonly Dictionary<string, IReadOnlyList<SonarProject>> _projects = [];
    private readonly Lock _gate = new();

    /// <summary>Projects seen at the last load or connection test; null when never loaded.</summary>
    public IReadOnlyList<SonarProject>? Known(string instanceId)
    {
        lock (_gate)
        {
            return _projects.GetValueOrDefault(instanceId);
        }
    }

    public void Remember(string instanceId, IReadOnlyList<SonarProject> projects)
    {
        lock (_gate)
        {
            _projects[instanceId] = projects;
        }
    }

    public void Forget(string instanceId)
    {
        lock (_gate)
        {
            _projects.Remove(instanceId);
        }
    }

    public async Task<SonarSession> SessionAsync(Instance instance, CancellationToken ct) =>
        await sessions.GetAsync(instance, store.GetToken(instance), ct).ConfigureAwait(false);

    /// <summary>All projects the token can browse, including those marked not visible.</summary>
    public async Task<IReadOnlyList<SonarProject>> LoadAsync(Instance instance, bool refresh = false, CancellationToken ct = default)
    {
        if (!refresh && Known(instance.Id) is { } known)
        {
            return known;
        }

        var session = await SessionAsync(instance, ct).ConfigureAwait(false);
        if (refresh)
        {
            session.ClearCaches();
        }

        var projects = (await session.Client.SearchProjectsAsync(ct).ConfigureAwait(false))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        Remember(instance.Id, projects);
        return projects;
    }

    /// <summary>Two facet-only searches per 50 projects: all open findings and the most severe ones.</summary>
    public async Task<IReadOnlyDictionary<string, ProjectCounts>> CountsAsync(Instance instance, IReadOnlyList<string> projectKeys, CancellationToken ct = default)
    {
        var session = await SessionAsync(instance, ct).ConfigureAwait(false);
        var critical = CriticalSeverities(session.Capabilities);
        var result = new Dictionary<string, ProjectCounts>(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in projectKeys.Chunk(Chunk))
        {
            var all = session.Client.SearchIssuesAsync(new IssueQuery { Projects = chunk, Facets = [FacetKind.Project], PageSize = 1 }, ct);
            var top = session.Client.SearchIssuesAsync(new IssueQuery { Projects = chunk, Severities = critical, Facets = [FacetKind.Project], PageSize = 1 }, ct);
            var totals = (await all.ConfigureAwait(false)).Facet(FacetKind.Project).ToDictionary(v => v.Value, v => v.Count, StringComparer.OrdinalIgnoreCase);
            var tops = (await top.ConfigureAwait(false)).Facet(FacetKind.Project).ToDictionary(v => v.Value, v => v.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var key in chunk)
            {
                result[key] = new ProjectCounts(tops.GetValueOrDefault(key), totals.GetValueOrDefault(key));
            }
        }

        return result;
    }

    /// <summary>Blocker and High (MQR) or Blocker and Critical (legacy), as far as the server knows them.</summary>
    public static IReadOnlyList<string> CriticalSeverities(ServerCapabilities caps) =>
        caps.Severities.Where(s => s is "BLOCKER" or "HIGH" or "CRITICAL").ToList();

    public async Task<ProjectMatrix> MatrixAsync(Instance instance, string project, string? branch, string? pullRequest, CancellationToken ct = default) =>
        await (await SessionAsync(instance, ct).ConfigureAwait(false)).MatrixAsync(project, branch, pullRequest, ct).ConfigureAwait(false);

    public async Task<(IReadOnlyList<BranchInfo> Branches, IReadOnlyList<PullRequestInfo> PullRequests)> BranchesAsync(Instance instance, string project, CancellationToken ct = default)
    {
        var session = await SessionAsync(instance, ct).ConfigureAwait(false);
        if (!session.Capabilities.HasBranches)
        {
            return ([], []);
        }

        var branches = session.Client.ListBranchesAsync(project, ct);
        var prs = session.Client.ListPullRequestsAsync(project, ct);
        return (await branches.ConfigureAwait(false), await prs.ConfigureAwait(false));
    }
}

using SonarMcp.Core.Caching;
using SonarMcp.Core.Instances;

namespace SonarMcp.Core.Sonar;

/// <summary>Severity × category counts of one project (one branch or pull request).</summary>
public sealed record ProjectMatrix(string Project, string? Branch, string? PullRequest, IReadOnlyDictionary<Category, IReadOnlyDictionary<string, long>> Cells)
{
    public long Count(Category c, string severity) =>
        Cells.TryGetValue(c, out var row) && row.TryGetValue(severity, out var n) ? n : 0;

    public long CategoryTotal(Category c) => Cells.TryGetValue(c, out var row) ? row.Values.Sum() : 0;

    /// <summary>Sum of all cells. An issue with impacts in two categories counts in both.</summary>
    public long Total => Cells.Values.Sum(r => r.Values.Sum());
}

/// <summary>
/// Everything one server process knows about one instance: the client and the caches
/// (projects and matrices in memory, rule texts on disk).
/// </summary>
public sealed class SonarSession
{
    private readonly TtlCache<string, IReadOnlyList<SonarProject>> _projects;
    private readonly TtlCache<string, ProjectMatrix> _matrices;
    private readonly TtlCache<string, IReadOnlyList<BranchInfo>> _branches;
    private readonly RuleCache _rules;

    public SonarSession(Instance instance, ISonarClient client, ServerSettings settings, RuleCache rules, TimeProvider? time = null, ISonarWriter? writer = null)
    {
        Instance = instance;
        Client = client;
        Writer = writer ?? client as ISonarWriter;
        Settings = settings;
        _rules = rules;
        var lifetime = TimeSpan.FromMinutes(Math.Max(0, settings.MatrixCacheMinutes));
        _projects = new(lifetime, time);
        _matrices = new(lifetime, time);
        _branches = new(lifetime, time);
    }

    /// <summary>The instance as last read from instances.json (hidden projects can change at runtime).</summary>
    public Instance Instance { get; internal set; }

    public ISonarClient Client { get; }

    /// <summary>Write access for sonar_comment and sonar_set_status; null when the session cannot write.</summary>
    public ISonarWriter? Writer { get; }

    public ServerSettings Settings { get; }

    public ServerCapabilities Capabilities => Client.Capabilities;

    /// <summary>Cache hits since start (for the "Cache hits" column of the log).</summary>
    public int CacheHits => _projects.Hits + _matrices.Hits + _branches.Hits + _ruleHits;

    private int _ruleHits;

    /// <summary>All projects the token can browse, without those marked not visible.</summary>
    public async Task<IReadOnlyList<SonarProject>> ProjectsAsync(CancellationToken ct)
    {
        var all = await _projects.GetAsync("", c => Client.SearchProjectsAsync(c), ct).ConfigureAwait(false);
        return all.Where(p => !Instance.IsHidden(p.Key)).ToList();
    }

    public Task<IReadOnlyList<BranchInfo>> BranchesAsync(string project, CancellationToken ct) =>
        _branches.GetAsync(project, c => Client.ListBranchesAsync(project, c), ct);

    public async Task<RuleInfo> RuleAsync(string ruleKey, CancellationToken ct)
    {
        var (rule, hit) = await _rules.GetAsync(Instance.Url, ruleKey, c => Client.GetRuleAsync(ruleKey, c), ct).ConfigureAwait(false);
        if (hit)
        {
            Interlocked.Increment(ref _ruleHits);
        }

        return rule;
    }

    /// <summary>
    /// The matrix of one project: one facet-only search (ps=1) per category, run in parallel.
    /// No finding is transferred.
    /// </summary>
    public Task<ProjectMatrix> MatrixAsync(string project, string? branch, string? pullRequest, CancellationToken ct) =>
        _matrices.GetAsync($"{project}|{branch}|{pullRequest}", async c =>
        {
            var rows = await Task.WhenAll(Categories.All.Select(async cat =>
            {
                var page = await Client.SearchIssuesAsync(new IssueQuery
                {
                    Projects = [project],
                    Categories = [cat],
                    Branch = branch,
                    PullRequest = pullRequest,
                    Facets = [FacetKind.Severity],
                    PageSize = 1,
                }, c).ConfigureAwait(false);
                IReadOnlyDictionary<string, long> row = page.Facet(FacetKind.Severity)
                    .GroupBy(v => v.Value.ToUpperInvariant())
                    .ToDictionary(g => g.Key, g => g.Sum(v => v.Count));
                return (cat, row);
            })).ConfigureAwait(false);
            return new ProjectMatrix(project, branch, pullRequest, rows.ToDictionary(r => r.cat, r => r.row));
        }, ct);

    public void ClearCaches()
    {
        _projects.Clear();
        _matrices.Clear();
        _branches.Clear();
    }
}

/// <summary>Creates (once per process and instance) the session; detects version and edition on first use.</summary>
public interface ISonarSessionFactory
{
    Task<SonarSession> GetAsync(Instance instance, string token, CancellationToken ct);
}

public sealed class SonarSessionFactory(InstanceStore store, ServerSettings settings, RuleCache rules, TimeProvider? time = null, Func<HttpMessageHandler>? handler = null)
    : ISonarSessionFactory
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, (string Fingerprint, SonarSession Session)> _sessions = [];

    /// <summary>Drops projects, matrices and branches of every session ("Restart" and "Clear cache" in the Manager).</summary>
    public void ClearCaches()
    {
        _gate.Wait();
        try
        {
            foreach (var (_, session) in _sessions.Values)
            {
                session.ClearCaches();
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<SonarSession> GetAsync(Instance instance, string token, CancellationToken ct)
    {
        var fingerprint = instance.Url + "|" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_sessions.TryGetValue(instance.Id, out var s) && s.Fingerprint == fingerprint)
            {
                s.Session.Instance = instance;
                return s.Session;
            }

            var http = new SonarHttp(instance, token, settings, handler?.Invoke());
            var (version, edition) = await SonarClient.DetectAsync(http, ct).ConfigureAwait(false);
            if (instance.Detected is null || instance.Detected.Version != version || instance.Detected.Edition != edition)
            {
                var detected = new DetectedServer(version, edition, _time.GetUtcNow());
                instance.Detected = detected;
                try
                {
                    // Changing instances.json makes every server re-check its tool list (list_changed).
                    store.Update(instance.Id, i => i.Detected = detected);
                }
                catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or ConfigurationException)
                {
                }
            }

            var session = new SonarSession(instance, new SonarClient(http, ServerCapabilities.From(version, edition)), settings, rules, _time, new SonarWriter(http));
            _sessions[instance.Id] = (fingerprint, session);
            return session;
        }
        finally
        {
            _gate.Release();
        }
    }
}

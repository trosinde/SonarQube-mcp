using SonarMcp.Core.Sonar;

namespace SonarMcp.Core.Instances;

/// <summary>Result of a connection test. <see cref="Error"/> is scrubbed and never contains the token.</summary>
public sealed record ConnectionTestResult(
    bool Ok,
    ServerCapabilities? Capabilities,
    IReadOnlyList<SonarProject> Projects,
    string? Error,
    SonarErrorKind? ErrorKind = null)
{
    /// <summary>Read and Write per project the token can browse.</summary>
    public IReadOnlyDictionary<string, ProjectRights> Rights { get; init; } = new Dictionary<string, ProjectRights>();

    public static ConnectionTestResult Failed(string error, SonarErrorKind? kind = null) => new(false, null, [], error, kind);
}

/// <summary>
/// Checks an instance: version and edition, the projects the token can browse and per project the
/// rights Read and Write (one issue search with ps=1 and the transitions of one open finding).
/// Updates <see cref="Instance.Detected"/>, <see cref="Instance.ProjectRights"/> and
/// <see cref="Instance.LastAuthFailure"/> in the store. GET only.
/// Used by "sonar-mcp instance test" and by the Manager.
/// </summary>
public sealed class ConnectionTester(InstanceStore store, ServerSettings settings, TimeProvider? time = null, Func<HttpMessageHandler>? handler = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>Tests a stored instance with its stored token, or with <paramref name="token"/> (a new token before saving).</summary>
    public async Task<ConnectionTestResult> TestAsync(Instance instance, string? token = null, bool persist = true, CancellationToken ct = default)
    {
        try
        {
            token ??= store.GetToken(instance);
        }
        catch (SecretUnreadableException ex)
        {
            return ConnectionTestResult.Failed(ex.Message);
        }

        var http = new SonarHttp(instance, token, settings, handler?.Invoke());
        try
        {
            var (version, edition) = await SonarClient.DetectAsync(http, ct).ConfigureAwait(false);
            var caps = ServerCapabilities.From(version, edition);
            var client = new SonarClient(http, caps);
            var projects = await client.SearchProjectsAsync(ct).ConfigureAwait(false);
            var rights = await CheckRightsAsync(client, projects.Select(p => p.Key).ToList(), _time.GetUtcNow(), ct).ConfigureAwait(false);
            if (persist)
            {
                Persist(instance, i =>
                {
                    i.Detected = new DetectedServer(version, edition, _time.GetUtcNow());
                    i.LastAuthFailure = null;
                    i.ProjectRights = new Dictionary<string, ProjectRights>(rights);
                });
            }

            return new ConnectionTestResult(true, caps, projects, null) { Rights = rights };
        }
        catch (SonarApiException ex)
        {
            if (persist && ex.Kind == SonarErrorKind.Unauthorized)
            {
                Persist(instance, i => i.LastAuthFailure = _time.GetUtcNow());
            }

            return ConnectionTestResult.Failed(SecretScrubber.Scrub(ex.Message, token), ex.Kind);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return ConnectionTestResult.Failed(SecretScrubber.Scrub(ex.Message, token), SonarErrorKind.Network);
        }
    }

    /// <summary>
    /// Read and Write per project: Read yes when the search works (no when 403), Write from the
    /// transitions of one open finding (n/a without open findings). The HTTP layer runs at most
    /// N requests in parallel.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, ProjectRights>> CheckRightsAsync(ISonarClient client, IReadOnlyList<string> projects, DateTimeOffset now, CancellationToken ct)
    {
        var results = await Task.WhenAll(projects.Select(async p =>
        {
            try
            {
                var page = await client.SearchIssuesAsync(new IssueQuery { Projects = [p], PageSize = 1, WithTransitions = true }, ct).ConfigureAwait(false);
                var write = page.Issues.Count == 0 ? RightValue.NotApplicable : ProjectRights.WriteFromTransitions(page.Issues[0].Transitions);
                return (p, new ProjectRights(RightValue.Yes, write, now));
            }
            catch (SonarApiException ex) when (ex.Kind is SonarErrorKind.Forbidden)
            {
                return (p, new ProjectRights(RightValue.No, RightValue.No, now));
            }
            catch (SonarApiException ex) when (ex.Kind is not SonarErrorKind.Unauthorized)
            {
                return (p, ProjectRights.Unknown with { CheckedAt = now });
            }
        })).ConfigureAwait(false);
        return results.ToDictionary(r => r.p, r => r.Item2, StringComparer.OrdinalIgnoreCase);
    }

    private void Persist(Instance instance, Action<Instance> change)
    {
        change(instance);
        if (store.GetAll().Any(i => i.Id == instance.Id))
        {
            store.Update(instance.Id, change);
        }
    }
}

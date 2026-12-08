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
    public static ConnectionTestResult Failed(string error, SonarErrorKind? kind = null) => new(false, null, [], error, kind);
}

/// <summary>
/// Checks an instance: version and edition, then the projects the token can browse. Updates
/// <see cref="Instance.Detected"/> and <see cref="Instance.LastAuthFailure"/> in the store. GET only.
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
            var projects = await new SonarClient(http, caps).SearchProjectsAsync(ct).ConfigureAwait(false);
            if (persist)
            {
                Persist(instance, i =>
                {
                    i.Detected = new DetectedServer(version, edition, _time.GetUtcNow());
                    i.LastAuthFailure = null;
                });
            }

            return new ConnectionTestResult(true, caps, projects, null);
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

    private void Persist(Instance instance, Action<Instance> change)
    {
        change(instance);
        if (store.GetAll().Any(i => i.Id == instance.Id))
        {
            store.Update(instance.Id, change);
        }
    }
}

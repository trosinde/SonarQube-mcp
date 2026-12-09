using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SonarMcp.Core.Instances;

namespace SonarMcp.Core.Sonar;

/// <summary>
/// HTTP access to one SonarQube instance (GET here; the only writing requests are built in SonarWriter): Basic auth with the token, gzip, keep-alive,
/// at most N parallel requests, timeout per request and one retry on 429/503.
/// </summary>
public sealed class SonarHttp
{
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _parallel;
    private readonly TimeSpan _timeout;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public SonarHttp(Instance instance, string token, ServerSettings settings, HttpMessageHandler? handler = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        InstanceName = instance.Name;
        _http = new HttpClient(handler ?? CreateHandler(), disposeHandler: handler is null)
        {
            BaseAddress = instance.BaseUri,
            Timeout = Timeout.InfiniteTimeSpan,
        };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(token + ":")));
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("sonar-mcp/1.0");
        _parallel = new SemaphoreSlim(Math.Max(1, settings.MaxParallelRequests));
        _timeout = TimeSpan.FromSeconds(Math.Max(1, settings.TimeoutSeconds));
        _delay = delay ?? Task.Delay;
    }

    public string InstanceName { get; }

    /// <summary>Number of HTTP requests sent (for tests and the "cache hit" column).</summary>
    public int RequestCount => _requests;

    private int _requests;

    private static SocketsHttpHandler CreateHandler() => new()
    {
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        // Company CAs from the Windows certificate store are trusted by the default validation.
    };

    public async Task<JsonNode> GetJsonAsync(string path, IEnumerable<KeyValuePair<string, string?>> query, CancellationToken ct)
    {
        var text = await GetTextAsync(path, query, ct).ConfigureAwait(false);
        try
        {
            return JsonNode.Parse(text) ?? throw new JsonException("empty");
        }
        catch (JsonException ex)
        {
            throw new SonarApiException(SonarErrorKind.InvalidResponse, $"SonarQube ({InstanceName}) sent an invalid answer for {path} – is the URL the SonarQube base URL?", null, ex);
        }
    }

    public Task<string> GetTextAsync(string path, IEnumerable<KeyValuePair<string, string?>> query, CancellationToken ct)
    {
        var url = BuildUrl(path, query);
        return SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url), path, null, ct);
    }

    /// <summary>
    /// Sends one request (built anew for the retry) with the parallel limit, the timeout and one retry on 429/503.
    /// A timeout is never retried. <paramref name="forbiddenHint"/> replaces the Browse hint of a 403.
    /// </summary>
    internal async Task<string> SendAsync(Func<HttpRequestMessage> request, string path, string? forbiddenHint, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            await _parallel.WaitAsync(ct).ConfigureAwait(false);
            HttpResponseMessage response;
            string body;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(_timeout);
                Interlocked.Increment(ref _requests);
                try
                {
                    using var message = request();
                    response = await _http.SendAsync(message, timeout.Token).ConfigureAwait(false);
                    body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new SonarApiException(SonarErrorKind.Timeout, $"SonarQube ({InstanceName}) did not answer within {_timeout.TotalSeconds:0} s ({path}).");
                }
                catch (HttpRequestException ex)
                {
                    throw new SonarApiException(SonarErrorKind.Network, $"SonarQube ({InstanceName}) not reachable: {ex.Message}", null, ex);
                }
            }
            finally
            {
                _parallel.Release();
            }

            using (response)
            {
                var status = (int)response.StatusCode;
                if (response.IsSuccessStatusCode)
                {
                    return body;
                }

                if (status is 429 or 503 && attempt == 0)
                {
                    var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2);
                    await _delay(wait > TimeSpan.FromSeconds(10) ? TimeSpan.FromSeconds(10) : wait, ct).ConfigureAwait(false);
                    continue;
                }

                throw Error(status, path, body, forbiddenHint);
            }
        }
    }

    private SonarApiException Error(int status, string path, string body, string? forbiddenHint)
    {
        var detail = ErrorText(body);
        var suffix = detail is null ? "" : $" SonarQube says: {detail}";
        return status switch
        {
            401 => new(SonarErrorKind.Unauthorized, $"Token for instance {InstanceName} rejected (401) – expired or revoked; replace it in SonarQube MCP Manager (or: sonar-mcp instance set-token {InstanceName}).", status),
            403 => new(SonarErrorKind.Forbidden, $"No permission (403) on {InstanceName} for {path} – {forbiddenHint ?? "the token's user needs “Browse” on the project"}.{suffix}", status),
            404 => new(SonarErrorKind.NotFound, $"Not found (404) on {InstanceName}: {path}.{suffix}", status),
            400 => new(SonarErrorKind.BadRequest, $"SonarQube ({InstanceName}) rejected the request (400).{suffix}", status),
            429 => new(SonarErrorKind.RateLimited, $"SonarQube ({InstanceName}) is rate limiting (429) – try again in a minute.", status),
            >= 500 => new(SonarErrorKind.Unavailable, $"SonarQube ({InstanceName}) answered {status} – the server has a problem; try again later.", status),
            _ => new(SonarErrorKind.InvalidResponse, $"SonarQube ({InstanceName}) answered {status} for {path}.{suffix}", status),
        };
    }

    internal static string? ErrorText(string body)
    {
        try
        {
            var msgs = JsonNode.Parse(body)?["errors"]?.AsArray().Select(e => e?["msg"]?.GetValue<string>()).Where(m => m is not null).ToList();
            return msgs is { Count: > 0 } ? string.Join(" ", msgs) : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    internal static string BuildUrl(string path, IEnumerable<KeyValuePair<string, string?>> query)
    {
        var parts = query.Where(kv => !string.IsNullOrEmpty(kv.Value)).Select(kv => Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(kv.Value!)).ToList();
        return parts.Count == 0 ? path : path + "?" + string.Join("&", parts);
    }
}

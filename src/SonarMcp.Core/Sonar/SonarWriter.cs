using System.Text.Json.Nodes;

namespace SonarMcp.Core.Sonar;

/// <summary>Result of one bulk_change request as SonarQube reports it (totals only, no keys).</summary>
public sealed record BulkChangeResult(int Total, int Success, int Ignored, int Failures);

/// <summary>
/// The only writing access to SonarQube: comments and status transitions of findings. Used by
/// sonar_comment, sonar_set_status and the Undo of a status job in the Manager.
/// </summary>
public interface ISonarWriter
{
    Task AddCommentAsync(string issueKey, string text, CancellationToken ct);

    Task DoTransitionAsync(string issueKey, string transition, CancellationToken ct);

    /// <summary>Comment and/or transition for up to <see cref="SonarWriter.MaxBulkKeys"/> findings, without notifications.</summary>
    Task<BulkChangeResult> BulkChangeAsync(IReadOnlyList<string> issueKeys, string? transition, string? comment, CancellationToken ct);
}

/// <summary>
/// <see cref="ISonarWriter"/> over the Web API. This file is the only place in src/ that sends
/// writing requests (checked by WriteGuardTests). A POST is never repeated after a timeout.
/// </summary>
public sealed class SonarWriter(SonarHttp http) : ISonarWriter
{
    public const int MaxBulkKeys = 500;

    private const string WriteHint = "the token's user needs “Administer Issues” on the project to change a status (“Browse” to comment)";

    public Task AddCommentAsync(string issueKey, string text, CancellationToken ct) =>
        PostAsync("api/issues/add_comment", [new("issue", issueKey), new("text", text)], ct);

    public Task DoTransitionAsync(string issueKey, string transition, CancellationToken ct) =>
        PostAsync("api/issues/do_transition", [new("issue", issueKey), new("transition", transition)], ct);

    public async Task<BulkChangeResult> BulkChangeAsync(IReadOnlyList<string> issueKeys, string? transition, string? comment, CancellationToken ct)
    {
        if (issueKeys.Count is 0 or > MaxBulkKeys)
        {
            throw new ArgumentOutOfRangeException(nameof(issueKeys), $"bulk_change takes 1 to {MaxBulkKeys} keys.");
        }

        var form = new List<KeyValuePair<string, string>> { new("issues", string.Join(",", issueKeys)), new("sendNotifications", "false") };
        if (transition is not null)
        {
            form.Add(new("do_transition", transition));
        }

        if (comment is not null)
        {
            form.Add(new("comment", comment));
        }

        var body = await PostAsync("api/issues/bulk_change", form, ct).ConfigureAwait(false);
        try
        {
            var json = JsonNode.Parse(body);
            int N(string name) => (int)(SonarClient.Long(json?[name]) ?? 0);
            return new BulkChangeResult(N("total"), N("success"), N("ignored"), N("failures"));
        }
        catch (System.Text.Json.JsonException)
        {
            // Older servers answer 204 without a body; the re-read after writing decides.
            return new BulkChangeResult(issueKeys.Count, 0, 0, 0);
        }
    }

    private Task<string> PostAsync(string path, IReadOnlyList<KeyValuePair<string, string>> form, CancellationToken ct) =>
        http.SendAsync(() => new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent(form) }, path, WriteHint, ct);
}

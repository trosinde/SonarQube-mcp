using System.Collections.Concurrent;
using System.Security.Cryptography;
using SonarMcp.Core.Sonar;

namespace SonarMcp.Core.Writes;

/// <summary>A finding as read by a dry run: enough to show it and to detect a change before writing.</summary>
public sealed record PreviewFinding(
    string Key,
    string Project,
    string Path,
    int? Line,
    string? Severity,
    string? Status,
    string? Resolution,
    DateTimeOffset? UpdateDate,
    IReadOnlyList<string> Transitions)
{
    public static PreviewFinding From(SonarIssue i) =>
        new(i.Key, i.Project, i.Path, i.Line, i.Severity, i.Status, i.Resolution, i.UpdateDate, i.Transitions);
}

/// <summary>
/// Result of a dry run. Lives only in the memory of the server process that made it, so it is
/// bound to that process and its client. The comment text is kept here and in the approval request only.
/// </summary>
public sealed record WritePreview
{
    public required string Id { get; init; }

    public required string Tool { get; init; }

    public required WriteAction Action { get; init; }

    /// <summary>Full comment as written to SonarQube (with prefix); null for a status change without comment.</summary>
    public string? Comment { get; init; }

    public required string InstanceId { get; init; }

    public required string InstanceName { get; init; }

    public string? Branch { get; init; }

    public string? PullRequest { get; init; }

    /// <summary>Rule key when the selection was a rule filter.</summary>
    public string? Rule { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }

    public required IReadOnlyList<PreviewFinding> Findings { get; init; }

    public IReadOnlyList<string> Projects => Findings.Select(f => f.Project).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
}

/// <summary>Previews of this process: valid until <see cref="WritePreview.ExpiresAt"/>, executed at most once.</summary>
public sealed class PreviewStore(TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, WritePreview> _previews = new(StringComparer.OrdinalIgnoreCase);

    public static string NewId() => "p-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();

    public void Add(WritePreview preview)
    {
        Purge();
        _previews[preview.Id] = preview;
    }

    /// <summary>The preview if it exists and has not expired; does not consume it.</summary>
    public WritePreview? Peek(string id)
    {
        Purge();
        return _previews.TryGetValue(id, out var p) ? p : null;
    }

    /// <summary>Removes and returns the preview; null when unknown, expired or already used.</summary>
    public WritePreview? Take(string id)
    {
        Purge();
        return _previews.TryRemove(id, out var p) && p.ExpiresAt > _time.GetUtcNow() ? p : null;
    }

    private void Purge()
    {
        var now = _time.GetUtcNow();
        foreach (var (id, p) in _previews)
        {
            if (p.ExpiresAt <= now)
            {
                _previews.TryRemove(id, out _);
            }
        }
    }
}

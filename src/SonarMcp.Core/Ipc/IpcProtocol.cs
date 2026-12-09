using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Serialization;
using SonarMcp.Core.Infrastructure;

namespace SonarMcp.Core.Ipc;

/// <summary>One approval request as shown in the notification and on the Log page.</summary>
public sealed record ApprovalRequest
{
    public string RequestId { get; init; } = Guid.NewGuid().ToString("N");

    public string Client { get; init; } = "";

    public string Tool { get; init; } = "";

    /// <summary>SonarQube instance name, e.g. "PROD".</summary>
    public string? Instance { get; init; }

    /// <summary>Project keys the call touches.</summary>
    public IReadOnlyList<string> Projects { get; init; } = [];

    /// <summary>Number of findings the call changes (write tools); null for reads.</summary>
    public int? FindingCount { get; init; }

    /// <summary>e.g. "Claude Code wants to accept 23 findings in SHOP".</summary>
    public string Title { get; init; } = "";

    /// <summary>Rule, count, projects and the first findings. The comment text is shown only here, never logged.</summary>
    public string Summary { get; init; } = "";

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }

    public int ProcessId { get; init; }

    /// <summary>Set for sonar_comment and sonar_set_status: what will be written.</summary>
    public WriteApproval? Write { get; init; }
}

/// <summary>A finding as listed in the write approval window.</summary>
public sealed record ApprovalFinding(string Key, string File, int? Line, string? Severity, string? Status);

/// <summary>
/// Details of a write for the approval window. The comment text travels only over the pipe:
/// it is never logged or stored, neither by the server nor by the Manager.
/// </summary>
public sealed record WriteApproval
{
    /// <summary>comment, accept, false_positive or reopen.</summary>
    public string Action { get; init; } = "";

    /// <summary>"accept 19", "comment on 3" – the text of the Allow button after "Allow – ".</summary>
    public string ButtonText { get; init; } = "";

    public int Count { get; init; }

    public string? Branch { get; init; }

    public string? PullRequest { get; init; }

    public string? Rule { get; init; }

    public string? PreviewId { get; init; }

    public DateTimeOffset? PreviewAt { get; init; }

    /// <summary>Findings changed since the dry run (they will be skipped); null without preview.</summary>
    public int? ChangedSince { get; init; }

    public string? Comment { get; init; }

    /// <summary>The first 10 findings.</summary>
    public IReadOnlyList<ApprovalFinding> First { get; init; } = [];
}

public enum ApprovalOutcome
{
    Approved,
    Denied,
    TimedOut,
    ManagerUnavailable,
}

public static class MessageTypes
{
    // server → manager
    public const string Register = "register";
    public const string Heartbeat = "heartbeat";
    public const string ApproveRequest = "approve-request";
    public const string ApproveCancel = "approve-cancel";

    // manager → server
    public const string ApproveResponse = "approve-response";
    public const string Pause = "pause";
    public const string Resume = "resume";
    public const string Reload = "reload";
    public const string State = "state";
    public const string Show = "show";

    /// <summary>Exit gracefully so an update can replace sonar-mcp.exe.</summary>
    public const string Exit = "exit";
}

/// <summary>Envelope for all pipe messages; only the fields of the given type are set.</summary>
public sealed record IpcMessage
{
    public string Type { get; init; } = "";

    public string? RequestId { get; init; }

    public bool? Approved { get; init; }

    public bool? Paused { get; init; }

    public string? ClientName { get; init; }

    public int? ProcessId { get; init; }

    public string? Version { get; init; }

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? LastCall { get; init; }

    public ApprovalRequest? Request { get; init; }
}

/// <summary>4-byte little-endian length prefix + UTF-8 JSON.</summary>
public static class IpcFraming
{
    public const int MaxMessageBytes = 1024 * 1024;

    private static readonly JsonSerializerOptions Options = new(Json.Compact)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static byte[] Encode(IpcMessage message)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(message, Options);
        if (json.Length > MaxMessageBytes)
        {
            throw new InvalidDataException("Message too large.");
        }

        var frame = new byte[4 + json.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, json.Length);
        json.CopyTo(frame, 4);
        return frame;
    }

    /// <summary>Reads one message; null at end of stream.</summary>
    public static async Task<IpcMessage?> ReadAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[4];
        if (!await ReadExactlyOrEof(stream, header, ct).ConfigureAwait(false))
        {
            return null;
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaxMessageBytes)
        {
            throw new InvalidDataException($"Invalid message length {length}.");
        }

        var body = new byte[length];
        if (!await ReadExactlyOrEof(stream, body, ct).ConfigureAwait(false))
        {
            throw new EndOfStreamException("Message incomplete.");
        }

        return JsonSerializer.Deserialize<IpcMessage>(body, Options);
    }

    private static async Task<bool> ReadExactlyOrEof(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read), ct).ConfigureAwait(false);
            if (n == 0)
            {
                if (read == 0)
                {
                    return false;
                }

                throw new EndOfStreamException("Message incomplete.");
            }

            read += n;
        }

        return true;
    }
}

/// <summary>Serialises writes from several tasks onto one stream.</summary>
public sealed class IpcWriter(Stream stream)
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task SendAsync(IpcMessage message, CancellationToken ct = default)
    {
        var frame = IpcFraming.Encode(message);
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(frame, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }
}

public interface IPipeClientTransport
{
    /// <summary>Connects to the Manager; null when it is not running.</summary>
    Task<Stream?> ConnectAsync(TimeSpan timeout, CancellationToken ct);
}

public static class PipeNames
{
    /// <summary>"SonarMcp-&lt;SID&gt;"; SONARMCP_PIPE overrides (tests, side-by-side installs).</summary>
    public static string ForCurrentUser()
    {
        var overridden = Environment.GetEnvironmentVariable("SONARMCP_PIPE");
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            return overridden;
        }

        if (OperatingSystem.IsWindows())
        {
            var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
            if (sid is not null)
            {
                return "SonarMcp-" + sid;
            }
        }

        return "SonarMcp-" + Environment.UserName;
    }
}

/// <summary>Client side of the Manager pipe; refuses pipes not owned by the current user.</summary>
public sealed class NamedPipeClientTransport(string pipeName) : IPipeClientTransport
{
    public string PipeName { get; } = pipeName;

    public async Task<Stream?> ConnectAsync(TimeSpan timeout, CancellationToken ct)
    {
        var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await client.ConnectAsync(timeout, ct).ConfigureAwait(false);
            return client;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            await client.DisposeAsync().ConfigureAwait(false);
            return null;
        }
    }
}

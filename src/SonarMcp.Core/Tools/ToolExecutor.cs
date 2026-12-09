using System.Diagnostics;
using System.Text.Json;
using SonarMcp.Core.Audit;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Ipc;
using SonarMcp.Core.Permissions;
using SonarMcp.Core.Sonar;
using SonarMcp.Core.Writes;

namespace SonarMcp.Core.Tools;

public sealed record ToolCallResult(string Text, bool IsError);

/// <summary>
/// Resolves the instance, applies permissions (block / approval / pause) per project, runs one
/// tool, maps errors to actionable messages and writes the audit record.
/// </summary>
public sealed class ToolExecutor
{
    public const string PausedText = "Paused by the user";
    public const string DeniedText = "Denied by the user";
    public const string TimedOutText = "No answer – denied";
    public const string NoManagerText = "SonarQube MCP Manager not running – approval not possible";

    private readonly InstanceStore _store;
    private readonly ISonarSessionFactory _sessions;
    private readonly AuditLog _audit;
    private readonly PermissionStore _permissions;
    private readonly IManagerChannel _manager;
    private readonly TimeProvider _time;
    private readonly Writes.PreviewStore _previews;
    private readonly Writes.JobStore _jobs;

    public ToolExecutor(InstanceStore store, ISonarSessionFactory sessions, AuditLog audit,
        PermissionStore? permissions = null, IManagerChannel? manager = null, TimeProvider? time = null)
    {
        _store = store;
        _sessions = sessions;
        _audit = audit;
        _permissions = permissions ?? new PermissionStore(store.Paths);
        _manager = manager ?? new NoManagerChannel();
        _time = time ?? TimeProvider.System;
        _previews = new Writes.PreviewStore(_time);
        _jobs = new Writes.JobStore(store.Paths, _time);
    }

    public PermissionStore Permissions => _permissions;

    /// <summary>Previews of this server process (dry runs of the write tools).</summary>
    public Writes.PreviewStore Previews => _previews;

    public Writes.JobStore Jobs => _jobs;

    public string Instructions()
    {
        try
        {
            return ServerInstructions.Build(_store.GetAll());
        }
        catch (ConfigurationException)
        {
            return ServerInstructions.Build([]);
        }
    }

    public IReadOnlyList<ToolDefinition> VisibleTools()
    {
        try
        {
            return ToolListing.Visible(_permissions.Get(), _store.GetAll());
        }
        catch (ConfigurationException)
        {
            return ToolCatalog.All;
        }
    }

    public async Task<ToolCallResult> ExecuteAsync(string toolName, IReadOnlyDictionary<string, JsonElement>? arguments, string clientName, CancellationToken ct = default)
    {
        var started = Stopwatch.GetTimestamp();
        var tool = ToolCatalog.Find(toolName);
        var args = new ToolArgs(arguments);
        Instance? instance = null;
        string? token = null;
        string? requestId = null;
        ToolInvocation? invocation = null;
        var cacheHitsBefore = 0;
        SonarSession? session = null;

        _manager.SetClientName(clientName);
        _manager.NotifyCall();

        ToolCallResult Finish(string text, bool isError, AuditOutcome outcome, string result)
        {
            text = SecretScrubber.Scrub(text, token);
            TryAudit(new AuditRecord
            {
                Time = _time.GetUtcNow(),
                Client = clientName,
                Tool = toolName,
                Instance = instance?.Name,
                Project = ProjectText(invocation?.Projects),
                DurationMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                Outcome = outcome,
                Result = result,
                IsWrite = tool?.IsWrite ?? false,
                Findings = invocation?.FindingCount,
                CacheHit = session is not null && session.CacheHits > cacheHitsBefore,
                RequestId = requestId,
                ProcessId = Environment.ProcessId,
                Step = invocation?.WriteStep,
                PreviewId = invocation?.PreviewId,
                JobId = invocation?.JobId,
                Done = invocation?.WriteCounts?.Done,
                Skipped = invocation?.WriteCounts?.Skipped,
                Failed = invocation?.WriteCounts?.Failed,
            });
            return new ToolCallResult(text, isError);
        }

        if (tool is null)
        {
            return Finish($"Unknown tool “{toolName}”.", true, AuditOutcome.Error, "unknown tool");
        }

        if (_manager.IsPaused)
        {
            return Finish(PausedText + " – resume in SonarQube MCP Manager.", true, AuditOutcome.Blocked, "paused");
        }

        try
        {
            PermissionSettings settings;
            try
            {
                settings = _permissions.Get();
            }
            catch (ConfigurationException ex)
            {
                // Fail closed: an unreadable permission file never grants rights.
                return Finish($"Permissions not readable – open SonarQube MCP Manager. {ex.Message}", true, AuditOutcome.Blocked, "blocked");
            }

            if (tool.NeedsInstance)
            {
                // Executing a preview: its instance, unless "instance" names one.
                var instanceName = args.String("instance")
                    ?? (tool.IsWrite && args.String("previewId") is { } pid ? _previews.Peek(pid)?.InstanceName : null);
                instance = Resolve(instanceName, out var error);
                if (instance is null)
                {
                    return Finish(error!, true, AuditOutcome.Error, "no instance");
                }

                if (ToolListing.BlockedEverywhere(tool, instance, settings))
                {
                    var decision = PermissionEvaluator.Evaluate(tool, instance, null, settings);
                    var reason = decision.Mode == PermissionMode.Blocked
                        ? decision.Reason + "."
                        : $"Blocked: no project of {instance.Name} has the write switch on – the user can turn it on under “Tools & permissions” in SonarQube MCP Manager.";
                    return Finish(reason, true, AuditOutcome.Blocked, "blocked");
                }

                token = _store.GetToken(instance);
                session = await _sessions.GetAsync(instance, token, ct).ConfigureAwait(false);
                cacheHitsBefore = session.CacheHits;
            }
            else if (PermissionEvaluator.Evaluate(tool, null, null, settings).Mode == PermissionMode.Blocked)
            {
                return Finish("Tool blocked.", true, AuditOutcome.Blocked, "blocked");
            }

            invocation = new ToolInvocation
            {
                Args = args,
                Session = session,
                Store = _store,
                Time = _time,
                Permissions = settings,
                CancellationToken = ct,
                Authorize = projects => AuthorizeAsync(tool, instance!, projects, settings, clientName, started, id => requestId = id, null, true, ct),
                AuthorizeWrite = (projects, write) => AuthorizeAsync(tool, instance!, projects, settings, clientName, started, id => requestId = id, write, write is not null, ct),
                Client = clientName,
                Previews = _previews,
                Jobs = _jobs,
            };

            var text = await tool.Handler(invocation).ConfigureAwait(false);
            MarkAuth(instance, failed: false);
            return Finish(text, false, AuditOutcome.Ok, "OK");
        }
        catch (ToolRefusedException ex)
        {
            return Finish(ex.Message, true, ex.Outcome, ex.AuditResult);
        }
        catch (SonarApiException ex)
        {
            if (ex.Kind == SonarErrorKind.Unauthorized)
            {
                MarkAuth(instance, failed: true);
            }

            return Finish(ex.Message, true, AuditOutcome.Error, ex.ShortResult);
        }
        catch (ToolArgumentException ex)
        {
            return Finish(ex.Message, true, AuditOutcome.Error, "invalid parameters");
        }
        catch (SecretUnreadableException ex)
        {
            return Finish(ex.Message, true, AuditOutcome.Error, SecretUnreadableException.ShortText);
        }
        catch (ConfigurationException ex)
        {
            return Finish($"Configuration invalid – open SonarQube MCP Manager. {ex.Message}", true, AuditOutcome.Error, "configuration invalid");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Finish("Canceled.", true, AuditOutcome.Error, "canceled");
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or FormatException or UnauthorizedAccessException or KeyNotFoundException)
        {
            return Finish($"Internal error ({ex.GetType().Name}): {ex.Message}", true, AuditOutcome.Error, "internal error");
        }
    }

    /// <summary>
    /// Applies the effective mode per project: Blocked projects drop out (named in the answer),
    /// Ask projects need one approval for the whole call.
    /// </summary>
    private async Task<ProjectAuthorization> AuthorizeAsync(ToolDefinition tool, Instance instance, IReadOnlyList<string> projects,
        PermissionSettings settings, string clientName, long started, Action<string> setRequestId, WriteApproval? write, bool mayAsk, CancellationToken ct)
    {
        var allowed = new List<string>();
        var ask = new List<string>();
        var refused = new List<(string, string)>();
        foreach (var p in projects)
        {
            var d = PermissionEvaluator.Evaluate(tool, instance, p, settings);
            switch (d.Mode)
            {
                case PermissionMode.Blocked:
                    refused.Add((p, d.Reason ?? "Tool blocked"));
                    break;
                case PermissionMode.Ask when mayAsk:
                    ask.Add(p);
                    break;
                default:
                    allowed.Add(p);
                    break;
            }
        }

        if (ask.Count > 0)
        {
            var now = _time.GetUtcNow();
            var request = new ApprovalRequest
            {
                Client = clientName,
                Tool = tool.Name,
                Instance = instance.Name,
                Projects = ask,
                Title = write is null ? $"{clientName} wants to run {tool.Name} in {ProjectText(ask)}" : $"{clientName} wants to {WritePhrase(write, ask)}",
                Summary = write is null
                    ? $"{tool.Name} on {instance.Name}: {ask.Count} project(s) – {ProjectText(ask, 10)}"
                    : $"{tool.Name} on {instance.Name}: {WritePhrase(write, ask)}" + (write.Rule is null ? "" : $" (rule {write.Rule})"),
                FindingCount = write?.Count,
                Write = write,
                CreatedAt = now,
                ExpiresAt = now + _manager.ApprovalTimeout,
                ProcessId = Environment.ProcessId,
            };
            setRequestId(request.RequestId);
            TryAudit(new AuditRecord
            {
                Time = now,
                Client = clientName,
                Tool = tool.Name,
                Instance = instance.Name,
                Project = ProjectText(ask),
                DurationMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                Outcome = AuditOutcome.Pending,
                Result = "waiting for approval",
                IsWrite = tool.IsWrite,
                Findings = write?.Count,
                RequestId = request.RequestId,
                ProcessId = Environment.ProcessId,
                Step = write is null ? null : Writes.WriteStep.Execute,
                PreviewId = write?.PreviewId,
            });

            var outcome = await _manager.RequestApprovalAsync(request, ct).ConfigureAwait(false);
            switch (outcome)
            {
                case ApprovalOutcome.Approved:
                    allowed.AddRange(ask);
                    break;
                case ApprovalOutcome.Denied:
                    throw new ToolRefusedException(DeniedText + ".", "denied", AuditOutcome.Denied);
                case ApprovalOutcome.TimedOut:
                    throw new ToolRefusedException($"{TimedOutText} (after {_manager.ApprovalTimeout.TotalMinutes:0.#} min).", "denied", AuditOutcome.Denied);
                default:
                    throw new ToolRefusedException(NoManagerText + ". Start the Manager or set the tool to “Allowed” under “Tools & permissions”.", "denied – Manager not running", AuditOutcome.Denied);
            }
        }

        return new ProjectAuthorization(allowed, refused);
    }

    private static string WritePhrase(WriteApproval write, IReadOnlyList<string> projects)
    {
        var where = projects.Count == 1 ? projects[0] : $"{projects.Count} projects";
        return (Writes.WriteActions.Parse(write.Action) ?? WriteAction.Comment).Phrase(write.Count, where);
    }

    public Instance? Resolve(string? name, out string? error)
    {
        var all = _store.GetAll();
        if (all.Count == 0)
        {
            error = "No SonarQube instance configured – add one in SonarQube MCP Manager (or: sonar-mcp instance add NAME URL).";
            return null;
        }

        var found = _store.Find(name);
        if (found is not null)
        {
            error = null;
            return found;
        }

        var names = string.Join(", ", all.Select(i => i.Name));
        error = string.IsNullOrWhiteSpace(name)
            ? $"No default instance set. Give “instance”: {names}."
            : $"Unknown instance “{name}”. Configured: {names}.";
        return null;
    }

    internal static string? ProjectText(IReadOnlyList<string>? projects, int max = 5)
    {
        if (projects is null || projects.Count == 0)
        {
            return null;
        }

        return projects.Count <= max ? string.Join(", ", projects) : string.Join(", ", projects.Take(max)) + $" +{projects.Count - max}";
    }

    private void MarkAuth(Instance? instance, bool failed)
    {
        if (instance is null || (instance.LastAuthFailure is not null) == failed)
        {
            return;
        }

        try
        {
            _store.Update(instance.Id, i => i.LastAuthFailure = failed ? _time.GetUtcNow() : null);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or ConfigurationException)
        {
            // Status is informational; never fail a call because of it.
        }
    }

    private void TryAudit(AuditRecord record)
    {
        try
        {
            _audit.Append(record);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Log not writable: {ex.Message}");
        }
    }
}

public static class ClientNames
{
    /// <summary>Maps MCP clientInfo names to the names shown in the Manager.</summary>
    public static string Display(string? clientInfoName)
    {
        if (string.IsNullOrWhiteSpace(clientInfoName))
        {
            return "unknown";
        }

        var n = clientInfoName.Trim().ToLowerInvariant();
        return n switch
        {
            _ when n.Contains("claude-code") || n == "claude code" => "Claude Code",
            _ when n.Contains("claude") => "Claude Desktop",
            _ when n.Contains("opencode") => "OpenCode",
            _ when n.Contains("visual studio code") || n.Contains("vscode") || n.Contains("copilot") => "VS Code / Copilot",
            _ => clientInfoName.Trim(),
        };
    }
}

using SonarMcp.Core;
using SonarMcp.Core.Ipc;
using SonarMcp.Core.Permissions;
using SonarMcp.Core.Tools;
using SonarMcp.Manager.Core.Mvvm;

namespace SonarMcp.Manager.Core.ViewModels;

public sealed record ApprovalDetail(string Label, string Value);

/// <summary>The approval window: "&lt;Client&gt; wants to … in &lt;project&gt;", details, countdown, Deny / Allow.</summary>
public sealed class ApprovalViewModel : ObservableObject
{
    private readonly TimeProvider _time;
    private string _remaining = "";

    public ApprovalViewModel(ApprovalRequest request, PermissionSettings settings, string? instanceId, TimeProvider? time = null)
    {
        Request = request;
        _time = time ?? TimeProvider.System;
        Headline = $"{Client(request)} wants to {Action(request.Tool)} in {ProjectText(request.Projects)}";
        Details =
        [
            new("Tool", request.Tool),
            new("Instance", request.Instance ?? "–"),
            new(request.Projects.Count == 1 ? "Project" : "Projects", ProjectList(request.Projects)),
            .. request.FindingCount is { } n ? [new ApprovalDetail("Findings", n.ToString(System.Globalization.CultureInfo.InvariantCulture))] : Array.Empty<ApprovalDetail>(),
            new("Data sent", DataSent(request.Tool)),
            new("Why asked", WhyAsked(request, settings, instanceId)),
        ];
        Tick();
    }

    public ApprovalRequest Request { get; }

    public string Headline { get; }

    public IReadOnlyList<ApprovalDetail> Details { get; }

    /// <summary>"Denied automatically in 1:24".</summary>
    public string Remaining { get => _remaining; private set => Set(ref _remaining, value); }

    public bool IsExpired => _time.GetUtcNow() >= Request.ExpiresAt;

    /// <summary>Updates the countdown; call once per second.</summary>
    public void Tick()
    {
        var left = Request.ExpiresAt - _time.GetUtcNow();
        if (left < TimeSpan.Zero)
        {
            left = TimeSpan.Zero;
        }

        Remaining = $"Denied automatically in {(int)left.TotalMinutes}:{left.Seconds:00}";
        OnPropertyChanged(nameof(IsExpired));
    }

    private static string Client(ApprovalRequest r) => string.IsNullOrWhiteSpace(r.Client) ? "An AI client" : r.Client;

    public static string Action(string tool) => tool switch
    {
        "sonar_overview" => "read the severity matrix",
        "sonar_list_branches" => "list branches",
        "sonar_findings_by_rule" => "list findings by rule",
        "sonar_analyze_rule" => "analyze findings with their code",
        "sonar_get_finding" => "read a finding with its code",
        _ => "run " + tool,
    };

    public static string DataSent(string tool) => tool switch
    {
        "sonar_analyze_rule" => "code snippets of ±5 lines, rule description",
        "sonar_get_finding" => "code snippet, rule description, comments and history",
        "sonar_findings_by_rule" => "rules, counts and file paths",
        "sonar_list_branches" => "branch names, quality gates and analysis dates",
        _ => "counts only",
    };

    private static string ProjectText(IReadOnlyList<string> projects) => projects.Count switch
    {
        0 => "all projects",
        1 => projects[0],
        _ => $"{projects.Count} projects",
    };

    private static string ProjectList(IReadOnlyList<string> projects) =>
        projects.Count == 0 ? "–" : string.Join(", ", projects.Take(10)) + (projects.Count > 10 ? $" and {projects.Count - 10} more" : "");

    private static string WhyAsked(ApprovalRequest r, PermissionSettings settings, string? instanceId)
    {
        if (ToolCatalog.Find(r.Tool) is not { } tool)
        {
            return "Set to Ask on Tools & permissions";
        }

        var (_, source) = PermissionEvaluator.Resolve(settings, tool, instanceId, r.Projects.Count == 1 ? r.Projects[0] : null);
        return source switch
        {
            ModeSource.ProjectTool or ModeSource.ProjectGroup => "Project set to Ask on Tools & permissions",
            ModeSource.InstanceTool or ModeSource.InstanceGroup => "Instance set to Ask on Tools & permissions",
            ModeSource.Tool => "Tool set to Ask on Tools & permissions",
            ModeSource.Group => $"Group {tool.Group.Display()} set to Ask on Tools & permissions",
            _ => "Ask is the default for this group",
        };
    }
}

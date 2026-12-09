using SonarMcp.Core;
using SonarMcp.Core.Audit;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Permissions;
using SonarMcp.Manager.Core.Clients;
using SonarMcp.Manager.Core.Ipc;
using SonarMcp.Manager.Core.Mvvm;
using SonarMcp.Manager.Core.Services;

namespace SonarMcp.Manager.Core.ViewModels;

/// <summary>Everything the view models share. Built once by the app (or a test).</summary>
public sealed class ManagerContext
{
    public required AppPaths Paths { get; init; }

    public required InstanceStore Instances { get; init; }

    public required PermissionStore Permissions { get; init; }

    public required AuditLog Audit { get; init; }

    public required ManagerHost Host { get; init; }

    public required ConnectionTester Tester { get; init; }

    /// <summary>Projects, branches and counts read live from SonarQube (GET only).</summary>
    public required ProjectCatalog Projects { get; init; }

    public required ClientSetupService Clients { get; init; }

    public required AutostartService Autostart { get; init; }

    public required ReminderScheduler Reminders { get; init; }

    public required ManagerEnvironment Environment { get; init; }

    public required IDialogs Dialogs { get; init; }

    public IUiDispatcher Dispatcher { get; init; } = new ImmediateDispatcher();

    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>config.json as loaded at start; the permissions page edits MaxWriteFindings.</summary>
    public ServerSettings Settings { get; set; } = new();

    /// <summary>Footer text after "v1.0.0 · " when no <see cref="Updates"/> service is set.</summary>
    public string UpdateStatus { get; set; } = "Updates: not configured";

    /// <summary>Velopack updates; null in tests and developer builds without the service.</summary>
    public Services.UpdateService? Updates { get; init; }

    public DateOnly Today => DateOnly.FromDateTime(Time.GetLocalNow().DateTime);

    /// <summary>Page switch requested by a view model: key ("instances", "projects", "wizard", …) and argument (instance id).</summary>
    public Action<string, string?> Navigate { get; set; } = (_, _) => { };

    /// <summary>Raised after instances or permissions were saved from any page.</summary>
    public event EventHandler? ConfigurationChanged;

    public void NotifyConfigurationChanged()
    {
        ConfigurationChanged?.Invoke(this, EventArgs.Empty);
        _ = Host.ReloadAsync();
    }

    public InstanceStatus StatusOf(Instance i) => ExpiryClassifier.Classify(i, Today, Instances.HasToken(i));

    public IReadOnlyList<Instance> SafeInstances()
    {
        try
        {
            return Instances.GetAll();
        }
        catch (ConfigurationException ex)
        {
            Dialogs.Error("Configuration", ex.Message);
            return [];
        }
    }

    public PermissionSettings SafePermissions()
    {
        try
        {
            return Permissions.Get();
        }
        catch (ConfigurationException ex)
        {
            Dialogs.Error("Permissions", ex.Message);
            return new PermissionSettings();
        }
    }
}

/// <summary>Pill for a traffic-light status.</summary>
public sealed record Pill(string Text, StatusLevel? Level, string? Tooltip = null)
{
    /// <summary>"g", "y", "r" or "n" (neutral) – matches the pill colours of the UI proposal.</summary>
    public string Tone => Level switch
    {
        StatusLevel.Ok => "g",
        StatusLevel.Warning => "y",
        StatusLevel.Error => "r",
        _ => "n",
    };
}

public static class RelativeTime
{
    public static string Since(DateTimeOffset? then, DateTimeOffset now)
    {
        if (then is null)
        {
            return "no call yet";
        }

        var d = now - then.Value;
        return d.TotalSeconds < 60 ? "just now"
            : d.TotalMinutes < 60 ? $"{(int)d.TotalMinutes} min ago"
            : d.TotalHours < 24 ? $"{(int)d.TotalHours} h ago"
            : $"{(int)d.TotalDays} days ago";
    }
}

/// <summary>Feature pills of an instance (Branches, Applications, Portfolios): green = available, grey = not.</summary>
public sealed record FeaturePill(string Name, bool Available)
{
    public string Tone => Available ? "g" : "n";

    public static IReadOnlyList<FeaturePill> For(SonarMcp.Core.Sonar.ServerCapabilities? caps) =>
    [
        new("Branches", caps?.HasBranches == true),
        new("Applications", caps?.HasApplications == true),
        new("Portfolios", caps?.HasPortfolios == true),
    ];
}

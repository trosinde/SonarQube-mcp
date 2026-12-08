using System.Text.Json;
using SonarMcp.Core;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Infrastructure;

namespace SonarMcp.Manager.Core.Services;

/// <summary>UI interactions the view models need; WPF implements them, tests fake them.</summary>
public interface IDialogs
{
    bool Confirm(string title, string message);

    /// <summary>Returns true = save, false = discard, null = cancel.</summary>
    bool? AskSaveChanges(string message);

    void Info(string title, string message);

    void Error(string title, string message);

    string? SaveFile(string title, string defaultName, string filter);

    string? PickFolder(string title);

    void OpenUrl(string url);

    void OpenFolder(string path);

    void CopyText(string text);
}

/// <summary>Where things are on this machine.</summary>
public sealed class ManagerEnvironment
{
    public required string LocalAppData { get; init; }

    public required string AppData { get; init; }

    public required string UserProfile { get; init; }

    /// <summary>Folder of the running Manager (contains sonar-mcp.exe).</summary>
    public required string AppDirectory { get; init; }

    public string Version { get; init; } = "1.0.0";

    public static ManagerEnvironment FromSystem(string version) => new()
    {
        LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        AppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        UserProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        AppDirectory = AppContext.BaseDirectory,
        Version = version,
    };

    /// <summary>%LOCALAPPDATA%\SonarMcp\current – the Velopack install folder that survives updates.</summary>
    public string InstalledDirectory => Path.Combine(LocalAppData, "SonarMcp", "current");

    public bool IsInstalled =>
        Path.GetFullPath(AppDirectory).TrimEnd('\\', '/').Equals(Path.GetFullPath(InstalledDirectory).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>The path written into client configs: the stable installed path, or the portable folder.</summary>
    public string ServerExePath => IsInstalled
        ? Path.Combine(InstalledDirectory, "sonar-mcp.exe")
        : Path.Combine(AppDirectory, "sonar-mcp.exe");

    /// <summary>Path for display, with %LOCALAPPDATA% instead of the user folder.</summary>
    public string ServerExeDisplayPath => ServerExePath.StartsWith(LocalAppData, StringComparison.OrdinalIgnoreCase)
        ? "%LOCALAPPDATA%" + ServerExePath[LocalAppData.Length..]
        : ServerExePath;

    public string ManagerExePath => Path.Combine(AppDirectory, "SonarMcp.Manager.exe");
}

/// <summary>HKCU\...\Run abstraction.</summary>
public interface IRunKey
{
    string? Get(string name);

    void Set(string name, string value);

    void Delete(string name);
}

/// <summary>"Start at sign-in" – per-user Run key, no admin rights.</summary>
public sealed class AutostartService(IRunKey runKey, string managerExePath)
{
    public const string ValueName = "SonarMcpManager";

    public string Command => $"\"{managerExePath}\" --minimized";

    public bool IsEnabled => runKey.Get(ValueName) is { } v && v.Contains(managerExePath, StringComparison.OrdinalIgnoreCase);

    public void Enable() => runKey.Set(ValueName, Command);

    public void Disable() => runKey.Delete(ValueName);

    public void Set(bool enabled)
    {
        if (enabled)
        {
            Enable();
        }
        else
        {
            Disable();
        }
    }
}

/// <summary>Daily token reminders; remembers per instance the last day a balloon was shown.</summary>
public sealed class ReminderScheduler(AppPaths paths, TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    private string FilePath => Path.Combine(paths.Root, "reminders.json");

    public sealed record Reminder(Instance Instance, string Text);

    /// <summary>Instances whose token expires within the lead time (or expired) and were not reminded today.</summary>
    public IReadOnlyList<Reminder> Due(IEnumerable<Instance> instances)
    {
        var today = DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
        var shown = Load();
        var result = new List<Reminder>();
        foreach (var i in instances)
        {
            var days = ExpiryClassifier.DaysLeft(i, today);
            if (days is null || days > i.ReminderDays)
            {
                continue;
            }

            if (shown.TryGetValue(i.Id, out var last) && last == today)
            {
                continue;
            }

            var text = days switch
            {
                < 0 => $"Token for {i.Name} has expired",
                0 => $"Token for {i.Name} expires today",
                1 => $"Token for {i.Name} expires in 1 day",
                _ => $"Token for {i.Name} expires in {days} days",
            };
            result.Add(new Reminder(i, text));
        }

        return result;
    }

    public void MarkShown(IEnumerable<Instance> instances)
    {
        var today = DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
        var shown = Load();
        foreach (var i in instances)
        {
            shown[i.Id] = today;
        }

        paths.EnsureCreated();
        FileUtil.WriteAllTextAtomic(FilePath, JsonSerializer.Serialize(shown, Json.File));
    }

    private Dictionary<string, DateOnly> Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<Dictionary<string, DateOnly>>(File.ReadAllText(FilePath), Json.File) ?? []
                : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

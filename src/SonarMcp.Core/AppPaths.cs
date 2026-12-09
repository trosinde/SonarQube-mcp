namespace SonarMcp.Core;

/// <summary>
/// Locations of the per-user data. Deliberately separate from the program folder
/// (%LOCALAPPDATA%\SonarMcp\ is the installer root and is removed on uninstall).
/// </summary>
public sealed class AppPaths
{
    public const string DataFolderName = "SonarMcpData";

    public AppPaths(string root)
    {
        Root = Path.GetFullPath(root);
    }

    /// <summary>%LOCALAPPDATA%\SonarMcpData, overridable with SONARMCP_DATA (tests, portable use).</summary>
    public static AppPaths Default()
    {
        var overridden = Environment.GetEnvironmentVariable("SONARMCP_DATA");
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            return new AppPaths(overridden);
        }

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new AppPaths(Path.Combine(local, DataFolderName));
    }

    public string Root { get; }

    /// <summary>Instances and project settings, without secrets.</summary>
    public string InstancesFile => Path.Combine(Root, "instances.json");

    /// <summary>Tunable limits (cache durations, timeouts, page budget).</summary>
    public string SettingsFile => Path.Combine(Root, "config.json");

    public string PermissionsFile => Path.Combine(Root, "permissions.json");

    public string SecretsDirectory => Path.Combine(Root, "secrets");

    public string LogsDirectory => Path.Combine(Root, "logs");

    /// <summary>One file per write job (keys, results, status before – never the comment text).</summary>
    public string JobsDirectory => Path.Combine(Root, "jobs");

    public string RuleCacheDirectory => Path.Combine(Root, "cache", "rules");

    public string SecretFile(string instanceId) => Path.Combine(SecretsDirectory, instanceId + ".bin");

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(SecretsDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }

    /// <summary>Short stable hash of the root, used to scope named mutexes per data root.</summary>
    internal string RootHash
    {
        get
        {
            var bytes = System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(Root.ToUpperInvariant()));
            return Convert.ToHexString(bytes, 0, 8);
        }
    }
}

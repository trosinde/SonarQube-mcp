using System.Diagnostics;
using System.Text.Json.Nodes;
using SonarMcp.Manager.Core.Services;

namespace SonarMcp.Manager.Core.Clients;

public enum ClientKind
{
    ClaudeCode,
    OpenCodeWsl,
    ClaudeDesktop,
    VsCode,
}

public sealed record ClientState(ClientKind Kind, string Name, bool IsConfigured, string? ConfigPath, string? Problem = null);

public sealed record WriteResult(string Path, string? BackupPath);

/// <summary>
/// Registers sonar-mcp.exe in MCP clients. Writes only the "sonarqube" entry, keeps everything else,
/// backs the file up first and never writes a token or server URL.
/// </summary>
public sealed class ClientSetupService(ManagerEnvironment env, TimeProvider? time = null)
{
    public const string ServerName = "sonarqube";

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public static string DisplayName(ClientKind kind) => kind switch
    {
        ClientKind.ClaudeCode => "Claude Code",
        ClientKind.OpenCodeWsl => "OpenCode (WSL)",
        ClientKind.ClaudeDesktop => "Claude Desktop",
        _ => "VS Code / Copilot",
    };

    /// <summary>Client names an MCP client reports in its handshake, matched case-insensitively.</summary>
    public static bool Matches(ClientKind kind, string clientName)
    {
        var n = clientName.ToLowerInvariant();
        return kind switch
        {
            ClientKind.ClaudeCode => n.Contains("claude-code") || n.Contains("claude code"),
            ClientKind.OpenCodeWsl => n.Contains("opencode"),
            ClientKind.ClaudeDesktop => n.Contains("claude-ai") || n.Contains("claude desktop"),
            _ => n.Contains("visual studio code") || n.Contains("vscode") || n.Contains("copilot"),
        };
    }

    public string ExePath => env.ServerExePath;

    /// <summary>The same program seen from WSL: C:\Users\… becomes /mnt/c/Users/….</summary>
    public string WslExePath => ToWslPath(ExePath);

    public static string ToWslPath(string windowsPath)
    {
        if (windowsPath.Length >= 3 && windowsPath[1] == ':' && windowsPath[2] is '\\' or '/')
        {
            return "/mnt/" + char.ToLowerInvariant(windowsPath[0]) + windowsPath[2..].Replace('\\', '/');
        }

        return windowsPath.Replace('\\', '/');
    }

    public string ClaudeDesktopConfig => Path.Combine(env.AppData, "Claude", "claude_desktop_config.json");

    public string VsCodeUserConfig => Path.Combine(env.AppData, "Code", "User", "mcp.json");

    public string ClaudeCodeConfig => Path.Combine(env.UserProfile, ".claude.json");

    /// <summary>Command for Claude Code (user scope).</summary>
    public string ClaudeCodeCommand => $"claude mcp add --scope user {ServerName} -- \"{ExePath}\" --stdio";

    public IReadOnlyList<ClientState> DetectAll() =>
        [Detect(ClientKind.ClaudeCode), Detect(ClientKind.OpenCodeWsl), Detect(ClientKind.ClaudeDesktop), Detect(ClientKind.VsCode)];

    /// <summary>Reads the client's config. OpenCode lives inside WSL and cannot be read from here: never "configured".</summary>
    public ClientState Detect(ClientKind kind)
    {
        if (kind == ClientKind.OpenCodeWsl)
        {
            return new(kind, DisplayName(kind), false, null);
        }

        var (path, entryPath) = Entry(kind);
        if (!File.Exists(path))
        {
            return new(kind, DisplayName(kind), false, path);
        }

        try
        {
            JsonNode? node = JsoncEditor.Parse(File.ReadAllText(path));
            foreach (var key in entryPath)
            {
                node = node?[key];
            }

            var configured = node is not null && node.ToJsonString().Contains("sonar-mcp", StringComparison.OrdinalIgnoreCase);
            return new(kind, DisplayName(kind), configured, path);
        }
        catch (Exception ex) when (ex is ClientConfigException or IOException or InvalidOperationException)
        {
            return new(kind, DisplayName(kind), false, path, ex.Message);
        }
    }

    private (string Path, string[] EntryPath) Entry(ClientKind kind) => kind switch
    {
        ClientKind.ClaudeCode => (ClaudeCodeConfig, ["mcpServers", ServerName]),
        ClientKind.ClaudeDesktop => (ClaudeDesktopConfig, ["mcpServers", ServerName]),
        _ => (VsCodeUserConfig, ["servers", ServerName]),
    };

    public JsonObject ClaudeDesktopEntry() => new() { ["command"] = ExePath, ["args"] = new JsonArray("--stdio") };

    public JsonObject OpenCodeEntry() => new() { ["type"] = "local", ["command"] = new JsonArray(WslExePath, "--stdio"), ["enabled"] = true };

    public JsonObject VsCodeEntry() => new() { ["type"] = "stdio", ["command"] = ExePath, ["args"] = new JsonArray("--stdio") };

    private static string Entry(JsonObject o) => $"\"{ServerName}\": {o.ToJsonString()}";

    /// <summary>Text for "Copy" on each card.</summary>
    public string Snippet(ClientKind kind) => kind switch
    {
        ClientKind.ClaudeCode => ClaudeCodeCommand,
        ClientKind.OpenCodeWsl => $"\"mcp\": {{ {Entry(OpenCodeEntry())} }}",
        ClientKind.ClaudeDesktop => $"\"mcpServers\": {{ {Entry(ClaudeDesktopEntry())} }}",
        _ => $"\"servers\": {{ {Entry(VsCodeEntry())} }}",
    };

    public WriteResult WriteClaudeDesktop() => WriteEntry(ClaudeDesktopConfig, ["mcpServers", ServerName], ClaudeDesktopEntry());

    public WriteResult WriteVsCode() => WriteEntry(VsCodeUserConfig, ["servers", ServerName], VsCodeEntry());

    /// <summary>Removes the "sonarqube" entry from Claude Desktop or VS Code; backs the file up first.</summary>
    public WriteResult? RemoveEntry(ClientKind kind)
    {
        var (path, entryPath) = Entry(kind);
        if (!File.Exists(path))
        {
            return null;
        }

        var original = File.ReadAllText(path);
        var updated = JsoncEditor.RemoveProperty(original, entryPath);
        return updated == original ? null : Replace(path, original, updated);
    }

    private const string FileRules = "Make a backup copy of the file first, change nothing else (no tokens, headers or other servers either) and keep the JSON valid.";

    /// <summary>
    /// Prompt to paste into an AI assistant that sets up the server itself. Built from the same entry the
    /// one-click write uses; contains no token, server URL or project key.
    /// </summary>
    public string Prompt(ClientKind kind) => kind switch
    {
        ClientKind.ClaudeCode =>
            $"Set up the MCP server “{ServerName}” for me: run {ClaudeCodeCommand}. If the entry already exists, " +
            $"remove it first with claude mcp remove --scope user {ServerName}. Then check with claude mcp list that “{ServerName}” is connected. " +
            "Do not add any tokens – SonarQube MCP Manager manages them.",
        ClientKind.OpenCodeWsl =>
            $"Edit my OpenCode config ~/.config/opencode/opencode.json (or opencode.jsonc if that exists): the entry {Entry(OpenCodeEntry())} " +
            "must be directly under “mcp” – add or replace it. The command is the Windows program, called from WSL. " +
            FileRules + " Then restart OpenCode.",
        ClientKind.ClaudeDesktop =>
            $"Edit the file {ClaudeDesktopConfig}: under “mcpServers”, add or replace the entry {Entry(ClaudeDesktopEntry())}. " +
            FileRules + " Then quit and restart Claude Desktop.",
        _ =>
            $"Edit my VS Code user file {VsCodeUserConfig}: under “servers”, add or replace the entry {Entry(VsCodeEntry())}. " +
            FileRules + $" Then open “MCP: List Servers” in VS Code and start “{ServerName}”.",
    };

    /// <summary>Where the setup prompt goes: the client itself, or an assistant that can edit the file.</summary>
    public static string PromptTarget(ClientKind kind) => kind switch
    {
        ClientKind.ClaudeCode => "Paste into Claude Code",
        ClientKind.OpenCodeWsl => "Paste into OpenCode",
        ClientKind.ClaudeDesktop => "Paste into Claude Code (Claude Desktop cannot edit its own config)",
        _ => "Paste into Copilot Chat in agent mode",
    };

    /// <summary>Example questions after setup ("Try it").</summary>
    public static IReadOnlyList<string> TryIt(string? instance, string? project) =>
    [
        instance is null ? "“Show the severity matrix for all projects.”" : $"“Show the severity matrix for all projects on {instance}.”",
        project is null ? "“Which rules cause the blocker and high security findings?”" : $"“Which rules cause the blocker and high security findings in {project}?”",
        "“Analyze all findings of the most frequent security rule and tell me which are real problems.”",
    ];

    /// <summary>Adds or replaces the entry; backs up an existing file; refuses invalid JSON.</summary>
    public WriteResult WriteEntry(string path, IReadOnlyList<string> entryPath, JsonNode entry)
    {
        var original = File.Exists(path) ? File.ReadAllText(path) : null;
        return Replace(path, original, JsoncEditor.SetProperty(original ?? "", entryPath, entry));
    }

    private WriteResult Replace(string path, string? original, string updated)
    {
        string? backup = null;
        if (original is not null)
        {
            backup = $"{path}.sonar-mcp-backup-{_time.GetLocalNow():yyyyMMddHHmmss}";
            File.Copy(path, backup, overwrite: true);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".sonar-mcp-tmp";
        File.WriteAllText(tmp, updated);
        File.Move(tmp, path, overwrite: true);
        return new WriteResult(path, backup);
    }

    /// <summary>Finds the claude CLI on PATH (claude.exe or claude.cmd).</summary>
    public static string? FindClaudeCli(string? pathVariable = null)
    {
        var path = pathVariable ?? Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in new[] { "claude.exe", "claude.cmd", "claude.bat" })
            {
                var candidate = Path.Combine(dir.Trim('"'), name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    public Task<(bool Ok, string Output)> AddToClaudeCodeAsync(CancellationToken ct = default) =>
        RunClaudeAsync(["mcp", "add", "--scope", "user", ServerName, "--", ExePath, "--stdio"], ct);

    public Task<(bool Ok, string Output)> RemoveFromClaudeCodeAsync(CancellationToken ct = default) =>
        RunClaudeAsync(["mcp", "remove", "--scope", "user", ServerName], ct);

    private static async Task<(bool Ok, string Output)> RunClaudeAsync(IEnumerable<string> args, CancellationToken ct)
    {
        var cli = FindClaudeCli();
        if (cli is null)
        {
            return (false, "Claude Code CLI (“claude”) not found. Copy the command and run it in a terminal.");
        }

        var psi = new ProcessStartInfo(cli)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi) ?? throw new InvalidOperationException("claude could not be started.");
        var stdout = p.StandardOutput.ReadToEndAsync(ct);
        var stderr = p.StandardError.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
        var output = ((await stdout) + (await stderr)).Trim();
        return (p.ExitCode == 0, output);
    }
}

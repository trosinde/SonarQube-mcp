using System.Diagnostics;
using System.Text.Json.Nodes;
using SonarMcp.Manager.Core.Services;

namespace SonarMcp.Manager.Core.Clients;

public enum ClientKind
{
    ClaudeCode,
    ClaudeDesktop,
    CopilotCli,
    VsCode,

    /// <summary>OpenCode on Windows; the Manager reads and writes its file.</summary>
    OpenCode,

    /// <summary>OpenCode in WSL: only an entry and a prompt to copy, the Manager cannot see the file.</summary>
    OpenCodeWsl,
}

/// <summary>OpenCode 1.x keeps servers directly under "mcp", 2.x under "mcp" → "servers".</summary>
public enum OpenCodeFormat
{
    V1,
    V2,
}

public sealed record ClientState(ClientKind Kind, string Name, bool IsConfigured, string? ConfigPath, string? Problem = null, string? Warning = null, string? Detail = null);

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
        ClientKind.ClaudeDesktop => "Claude Desktop",
        ClientKind.CopilotCli => "GitHub Copilot CLI",
        ClientKind.OpenCode => "OpenCode",
        ClientKind.OpenCodeWsl => "OpenCode (WSL)",
        _ => "VS Code / Copilot",
    };

    /// <summary>
    /// Client names an MCP client reports in its handshake, matched case-insensitively. OpenCode reports the same name in
    /// Windows and WSL and counts for OpenCode; every Copilot client is logged as "VS Code / Copilot" and counts there.
    /// </summary>
    public static bool Matches(ClientKind kind, string clientName)
    {
        var n = clientName.ToLowerInvariant();
        return kind switch
        {
            ClientKind.ClaudeCode => n.Contains("claude-code") || n.Contains("claude code"),
            ClientKind.ClaudeDesktop => n.Contains("claude-ai") || n.Contains("claude desktop"),
            ClientKind.OpenCode => n.Contains("opencode"),
            ClientKind.CopilotCli or ClientKind.OpenCodeWsl => false,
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

    public string CopilotCliConfig => Path.Join(env.UserProfile, ".copilot", "mcp-config.json");

    /// <summary>opencode.jsonc, or opencode.json when only that exists.</summary>
    public string OpenCodeConfig
    {
        get
        {
            var dir = Path.Join(env.UserProfile, ".config", "opencode");
            var json = Path.Join(dir, "opencode.json");
            var jsonc = Path.Join(dir, "opencode.jsonc");
            return File.Exists(json) && !File.Exists(jsonc) ? json : jsonc;
        }
    }

    public const string OpenCodeWslConfig = "~/.config/opencode/opencode.json";

    public const string OpenCodeDuplicateWarning = "“sonarqube” is under “mcp” and under “mcp” → “servers” – keep one";

    public const string CopilotCliMissing = "Copilot CLI (“copilot”) not found on PATH – copy the command or write the file.";

    public static string VsCodeWorkspaceConfig(string folder) => Path.Join(folder, ".vscode", "mcp.json");

    /// <summary>Command for Claude Code (user scope).</summary>
    public string ClaudeCodeCommand => $"claude mcp add --scope user {ServerName} -- \"{ExePath}\" --stdio";

    /// <summary>Command for GitHub Copilot CLI (user configuration).</summary>
    public string CopilotCliCommand => $"copilot mcp add {ServerName} -- \"{ExePath}\" --stdio";

    /// <summary>The clients whose configuration the Manager can read, in page order (without OpenCode in WSL).</summary>
    public IReadOnlyList<ClientState> DetectAll() =>
        [Detect(ClientKind.ClaudeCode), Detect(ClientKind.ClaudeDesktop), Detect(ClientKind.CopilotCli), Detect(ClientKind.VsCode), Detect(ClientKind.OpenCode)];

    /// <summary>Reads the client's config. The file in WSL cannot be read from here: never "configured".</summary>
    public ClientState Detect(ClientKind kind)
    {
        if (kind == ClientKind.OpenCodeWsl)
        {
            return new(kind, DisplayName(kind), false, null);
        }

        var path = ConfigPath(kind);
        if (!File.Exists(path))
        {
            return new(kind, DisplayName(kind), false, path);
        }

        try
        {
            var root = JsoncEditor.Parse(File.ReadAllText(path));
            var found = EntryPaths(kind).Count(p => PointsToServer(root, p));
            return kind == ClientKind.OpenCode
                ? new(kind, DisplayName(kind), found > 0, path,
                    Warning: found > 1 ? OpenCodeDuplicateWarning : null,
                    Detail: OpenCodeFormatOf(root) == OpenCodeFormat.V2 ? "format 2.x" : "format 1.x")
                : new(kind, DisplayName(kind), found > 0, path);
        }
        catch (Exception ex) when (ex is ClientConfigException or IOException or InvalidOperationException)
        {
            return new(kind, DisplayName(kind), false, path, ex.Message);
        }
    }

    private static bool PointsToServer(JsonNode? node, IReadOnlyList<string> entryPath)
    {
        foreach (var key in entryPath)
        {
            node = node?[key];
        }

        return node is not null && node.ToJsonString().Contains("sonar-mcp", StringComparison.OrdinalIgnoreCase);
    }

    private string ConfigPath(ClientKind kind) => kind switch
    {
        ClientKind.ClaudeCode => ClaudeCodeConfig,
        ClientKind.ClaudeDesktop => ClaudeDesktopConfig,
        ClientKind.CopilotCli => CopilotCliConfig,
        ClientKind.VsCode => VsCodeUserConfig,
        ClientKind.OpenCode => OpenCodeConfig,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "The Manager cannot access the OpenCode file in WSL."),
    };

    /// <summary>Where the entry can be; only OpenCode has two levels (1.x and 2.x).</summary>
    private static IReadOnlyList<IReadOnlyList<string>> EntryPaths(ClientKind kind) => kind switch
    {
        ClientKind.VsCode => [["servers", ServerName]],
        ClientKind.OpenCode or ClientKind.OpenCodeWsl => [OpenCodeEntryPath(OpenCodeFormat.V1), OpenCodeEntryPath(OpenCodeFormat.V2)],
        _ => [["mcpServers", ServerName]],
    };

    /// <summary>2.x when "mcp" holds an object "servers", otherwise 1.x (also for a missing file).</summary>
    public static OpenCodeFormat OpenCodeFormatOf(JsonNode? root) =>
        root?["mcp"]?["servers"] is JsonObject ? OpenCodeFormat.V2 : OpenCodeFormat.V1;

    /// <summary>Format of the OpenCode config on disk; 1.x when the file is missing or not valid JSON.</summary>
    public OpenCodeFormat DetectOpenCodeFormat()
    {
        var file = OpenCodeConfig;
        try
        {
            return File.Exists(file) ? OpenCodeFormatOf(JsoncEditor.Parse(File.ReadAllText(file))) : OpenCodeFormat.V1;
        }
        catch (Exception ex) when (ex is ClientConfigException or IOException or InvalidOperationException)
        {
            return OpenCodeFormat.V1;
        }
    }

    public static IReadOnlyList<string> OpenCodeEntryPath(OpenCodeFormat format) =>
        format == OpenCodeFormat.V2 ? ["mcp", "servers", ServerName] : ["mcp", ServerName];

    public JsonObject ClaudeDesktopEntry() => new() { ["command"] = ExePath, ["args"] = new JsonArray("--stdio") };

    public JsonObject CopilotCliEntry() => new()
    {
        ["type"] = "local",
        ["command"] = ExePath,
        ["args"] = new JsonArray("--stdio"),
        ["tools"] = new JsonArray("*"),
    };

    public JsonObject VsCodeEntry() => new() { ["type"] = "stdio", ["command"] = ExePath, ["args"] = new JsonArray("--stdio") };

    public JsonObject OpenCodeEntry() => OpenCodeEntry(ExePath);

    public JsonObject OpenCodeWslEntry() => OpenCodeEntry(WslExePath);

    private static JsonObject OpenCodeEntry(string exe) => new() { ["type"] = "local", ["command"] = new JsonArray(exe, "--stdio"), ["enabled"] = true };

    private static string Entry(JsonObject o) => $"\"{ServerName}\": {o.ToJsonString()}";

    /// <summary>The command or JSON entry shown on the page and copied with "Copy command" / "Copy JSON".</summary>
    public string Snippet(ClientKind kind)
    {
        var exe = ExePath.Replace("\\", "\\\\", StringComparison.Ordinal);
        return kind switch
        {
            ClientKind.ClaudeCode => ClaudeCodeCommand,
            ClientKind.ClaudeDesktop => $"\"{ServerName}\": {{ \"command\": \"{exe}\", \"args\": [\"--stdio\"] }}",
            ClientKind.CopilotCli => CopilotCliCommand,
            ClientKind.OpenCode => $"\"{ServerName}\": {{ \"type\": \"local\", \"command\": [\"{exe}\", \"--stdio\"], \"enabled\": true }}",
            ClientKind.OpenCodeWsl => Entry(OpenCodeWslEntry()),
            _ => $"\"{ServerName}\": {{ \"type\": \"stdio\", \"command\": \"{exe}\", \"args\": [\"--stdio\"] }}",
        };
    }

    public WriteResult WriteClaudeDesktop() => WriteEntry(ClaudeDesktopConfig, ["mcpServers", ServerName], ClaudeDesktopEntry());

    public WriteResult WriteCopilotCli() => WriteEntry(CopilotCliConfig, ["mcpServers", ServerName], CopilotCliEntry());

    public WriteResult WriteVsCode(string? workspaceFolder = null) =>
        WriteEntry(workspaceFolder is null ? VsCodeUserConfig : VsCodeWorkspaceConfig(workspaceFolder), ["servers", ServerName], VsCodeEntry());

    /// <summary>Writes into the level of the format the existing file uses; other servers stay where they are.</summary>
    public WriteResult WriteOpenCode() => WriteEntry(OpenCodeConfig, OpenCodeEntryPath(DetectOpenCodeFormat()), OpenCodeEntry());

    /// <summary>
    /// Removes the "sonarqube" entry from the client's file (OpenCode: from both levels); backs the file up first.
    /// Null when there is no entry.
    /// </summary>
    public WriteResult? RemoveEntry(ClientKind kind)
    {
        var path = ConfigPath(kind);
        if (!File.Exists(path))
        {
            return null;
        }

        var original = File.ReadAllText(path);
        var updated = EntryPaths(kind).Aggregate(original, JsoncEditor.RemoveProperty);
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
        ClientKind.ClaudeDesktop =>
            $"Edit the file {ClaudeDesktopConfig}: under “mcpServers”, add or replace the entry {Entry(ClaudeDesktopEntry())}. " +
            FileRules + " Then quit and restart Claude Desktop.",
        ClientKind.CopilotCli =>
            $"Set up the MCP server “{ServerName}” for me: run {CopilotCliCommand}. If an entry with this name already exists in " +
            $"~/.copilot/mcp-config.json, replace it. Then check with copilot mcp list that “{ServerName}” is listed. " +
            "Do not add any tokens or headers – SonarQube MCP Manager manages them.",
        ClientKind.OpenCode => OpenCodePrompt(OpenCodeConfig, OpenCodeEntry()),
        ClientKind.OpenCodeWsl => OpenCodePrompt(OpenCodeWslConfig + " in WSL", OpenCodeWslEntry()),
        _ =>
            $"Edit my VS Code user file {VsCodeUserConfig}: under “servers”, add or replace the entry {Entry(VsCodeEntry())}. " +
            FileRules + $" Then open “MCP: List Servers” in VS Code and start “{ServerName}”.",
    };

    private static string OpenCodePrompt(string file, JsonObject entry) =>
        $"First run opencode --version. Then edit the file {file} (or opencode.jsonc next to it if that exists): with OpenCode 1.x the entry " +
        "belongs directly under “mcp”, with OpenCode 2.x under “mcp” → “servers”. " +
        $"Add or replace the entry {Entry(entry)} there. Do not move other servers between the two levels. " +
        FileRules + " Then restart OpenCode.";

    /// <summary>Who the prompt is for.</summary>
    public static string PromptTarget(ClientKind kind) => kind switch
    {
        ClientKind.ClaudeCode => "Paste into Claude Code",
        ClientKind.ClaudeDesktop => "for an assistant with file access (e.g. Claude Code)",
        ClientKind.CopilotCli => "Paste into Copilot CLI",
        ClientKind.OpenCode or ClientKind.OpenCodeWsl => "Paste into OpenCode",
        _ => "Paste into Copilot Chat in agent mode",
    };

    /// <summary>Question to check the setup after restarting the client; with a project key when one is known.</summary>
    public static string TestQuestion(string? project) => project is null
        ? "Test question after the restart: “Show the severity matrix for all projects.”"
        : $"Test question after the restart: “Show the severity matrix for all projects.” or “Which rules cause the blocker and high security findings in {project}?”";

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
    public static string? FindClaudeCli(string? pathVariable = null) => FindCli("claude", pathVariable);

    /// <summary>Finds the GitHub Copilot CLI on PATH (copilot.exe or copilot.cmd).</summary>
    public static string? FindCopilotCli(string? pathVariable = null) => FindCli("copilot", pathVariable);

    private static string? FindCli(string command, string? pathVariable)
    {
        var path = pathVariable ?? Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var extension in new[] { ".exe", ".cmd", ".bat" })
            {
                var candidate = Path.Join(dir.Trim('"'), command + extension);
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

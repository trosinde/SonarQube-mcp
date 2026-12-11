using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace SonarMcp.IntegrationTests;

/// <summary>Result of a tools/call: the text Claude Code would see.</summary>
public sealed record ToolResult(bool IsError, string Text)
{
    /// <summary>The first line: the summary the server puts in front of the JSON.</summary>
    public string Summary => Text.Split('\n')[0];

    public JsonNode? Body => Text.IndexOf('\n') is var i and > 0 ? JsonNode.Parse(Text[(i + 1)..]) : null;
}

/// <summary>
/// The real sonar-mcp process with its own data root. Runs the instance CLI and speaks JSON-RPC over
/// stdio like Claude Code does. Every stdout line must be JSON-RPC; diagnostics belong to stderr.
/// </summary>
public sealed class McpProcess : IAsyncDisposable
{
    private readonly Dictionary<string, string> _env = [];
    private Process? _server;
    private int _id;
    private readonly StringBuilder _stderr = new();

    public McpProcess()
    {
        DataRoot = Directory.CreateTempSubdirectory("sonarmcp-it-").FullName;
        _env["SONARMCP_DATA"] = DataRoot;
        // A pipe nobody listens on: tools that need an approval report that the Manager is not running.
        _env["SONARMCP_PIPE"] = "SonarMcp-it-" + Guid.NewGuid().ToString("N");
    }

    public string DataRoot { get; }

    public string Stderr
    {
        get
        {
            lock (_stderr)
            {
                return _stderr.ToString();
            }
        }
    }

    public void SetEnvironment(string name, string value) => _env[name] = value;

    /// <summary>config.json in the data root (e.g. a short timeout).</summary>
    public void WriteSettings(JsonObject settings) => File.WriteAllText(Path.Combine(DataRoot, "config.json"), settings.ToJsonString());

    /// <summary>Registers an instance through the CLI. The token goes to stdin (stored with DPAPI on Windows) and to SONARMCP_TOKEN_&lt;NAME&gt; (elsewhere).</summary>
    public async Task AddInstanceAsync(string name, Uri url, string token, bool isDefault = false)
    {
        _env["SONARMCP_TOKEN_" + name.ToUpperInvariant()] = token;
        string[] args = ["instance", "add", name, url.ToString().TrimEnd('/'), "--allow-http", .. isDefault ? new[] { "--default" } : []];
        var (exit, output, error) = await RunCliAsync(args, token + "\n");
        Assert.True(exit == 0, $"instance add failed ({exit}): {output} {error}");
    }

    public async Task<(int Exit, string Output, string Error)> RunCliAsync(string[] args, string stdin = "")
    {
        using var p = Process.Start(StartInfo(args))!;
        await p.StandardInput.WriteAsync(stdin);
        p.StandardInput.Close();
        var output = p.StandardOutput.ReadToEndAsync();
        var error = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await p.WaitForExitAsync(cts.Token);
        return (p.ExitCode, await output, await error);
    }

    /// <summary>Starts sonar-mcp --stdio and initializes the MCP session as Claude Code.</summary>
    public async Task<JsonNode> StartAsync()
    {
        _server = Process.Start(StartInfo(["--stdio"]))!;
        _server.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (_stderr)
                {
                    _stderr.AppendLine(e.Data);
                }
            }
        };
        _server.BeginErrorReadLine();
        var init = await RequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = "2025-06-18",
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "claude-code", ["version"] = "2.0.0" },
        });
        await SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" });
        return init["result"]!;
    }

    public async Task<IReadOnlyList<string>> ListToolsAsync()
    {
        var result = await RequestAsync("tools/list", new JsonObject());
        return result["result"]!["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()).ToList();
    }

    public async Task<ToolResult> CallAsync(string tool, JsonObject? arguments = null)
    {
        var msg = await RequestAsync("tools/call", new JsonObject { ["name"] = tool, ["arguments"] = arguments ?? new JsonObject() });
        Assert.True(msg["error"] is null, $"{tool}: JSON-RPC error {msg["error"]}");
        var result = msg["result"]!;
        var text = string.Concat(result["content"]!.AsArray().Select(c => c!["text"]?.GetValue<string>()));
        return new ToolResult(result["isError"]?.GetValue<bool>() ?? false, text);
    }

    private async Task SendAsync(JsonObject message)
    {
        await _server!.StandardInput.WriteLineAsync(message.ToJsonString());
        await _server.StandardInput.FlushAsync();
    }

    private async Task<JsonNode> RequestAsync(string method, JsonObject @params)
    {
        var id = ++_id;
        await SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = @params });
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        while (true)
        {
            var line = await _server!.StandardOutput.ReadLineAsync(cts.Token)
                ?? throw new EndOfStreamException($"sonar-mcp ended. stderr:\n{Stderr}");
            JsonNode msg;
            try
            {
                msg = JsonNode.Parse(line)!;
            }
            catch (System.Text.Json.JsonException)
            {
                throw new Xunit.Sdk.XunitException($"Non-JSON line on stdout (stdout belongs to MCP): {line}");
            }

            Assert.Equal("2.0", msg["jsonrpc"]?.GetValue<string>());
            if (msg["id"] is JsonValue v && v.TryGetValue<int>(out var got) && got == id)
            {
                return msg;
            }
        }
    }

    private ProcessStartInfo StartInfo(IEnumerable<string> args)
    {
        var (file, prefix) = ServerCommand();
        var psi = new ProcessStartInfo(file)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardInputEncoding = new UTF8Encoding(false),
        };
        foreach (var a in prefix.Concat(args))
        {
            psi.ArgumentList.Add(a);
        }

        foreach (var (k, v) in _env)
        {
            psi.Environment[k] = v;
        }

        return psi;
    }

    /// <summary>SONARMCP_EXE (e.g. the published sonar-mcp.exe) or the server's build output next to this test's output.</summary>
    internal static (string File, string[] Prefix) ServerCommand()
    {
        if (Environment.GetEnvironmentVariable("SONARMCP_EXE") is { Length: > 0 } exe)
        {
            return exe.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? ("dotnet", [exe]) : (exe, []);
        }

        // tests/SonarMcp.IntegrationTests/bin/<Configuration>/net10.0/ → src/SonarMcp.Server/bin/<Configuration>/net10.0/
        var here = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var tfm = here.Name;
        var configuration = here.Parent!.Name;
        var repo = here.Parent.Parent!.Parent!.Parent!.Parent!.FullName;
        var dll = Path.Combine(repo, "src", "SonarMcp.Server", "bin", configuration, tfm, "sonar-mcp.dll");
        if (!File.Exists(dll))
        {
            throw new FileNotFoundException("sonar-mcp.dll not found – build SonarMcp.slnx first or set SONARMCP_EXE.", dll);
        }

        return ("dotnet", [dll]);
    }

    public async ValueTask DisposeAsync()
    {
        if (_server is not null)
        {
            try
            {
                _server.StandardInput.Close();
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await _server.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                _server.Kill(entireProcessTree: true);
            }

            _server.Dispose();
        }

        try
        {
            Directory.Delete(DataRoot, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

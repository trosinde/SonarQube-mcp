using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Server;
using SonarMcp.Core;
using SonarMcp.Core.Audit;
using SonarMcp.Core.Caching;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Ipc;
using SonarMcp.Core.Permissions;
using SonarMcp.Core.Sonar;
using SonarMcp.Core.Tools;
using SonarMcp.Server;

// stderr is read by MCP clients as UTF-8; stdout is owned by the MCP transport.
Console.SetError(new StreamWriter(Console.OpenStandardError(), new System.Text.UTF8Encoding(false)) { AutoFlush = true });

if (args.Contains("--version"))
{
    Console.Error.WriteLine($"{McpSetup.ServerName} {McpSetup.Version}");
    return 0;
}

var paths = AppPaths.Default();
var store = new InstanceStore(paths, SecretProtectors.CreateDefault());

ServerSettings settings;
try
{
    settings = ServerSettings.Load(paths);
}
catch (ConfigurationException ex)
{
    Console.Error.WriteLine($"Warning: {ex.Message} – using defaults.");
    settings = new ServerSettings();
}

if (args.FirstOrDefault() == "instance")
{
    Console.OutputEncoding = new System.Text.UTF8Encoding(false);
    return await InstanceCommand.RunAsync(args, store, settings, Console.In, Console.Out, Console.Error, permissions: new SonarMcp.Core.Permissions.PermissionStore(paths));
}

if (!args.Contains("--stdio"))
{
    Console.Error.WriteLine($"""
        {McpSetup.ServerName} {McpSetup.Version} – MCP server for SonarQube

        Usage:  sonar-mcp --stdio
                sonar-mcp instance …   (set up instances and tokens; see “sonar-mcp instance”)

        The server is started by an MCP client (Claude Code, OpenCode, VS Code).
        SonarQube MCP Manager manages instances, tokens and permissions.
        """);
    return 2;
}

var audit = new AuditLog(paths);
try
{
    paths.EnsureCreated();
    audit.Cleanup();
    new SonarMcp.Core.Writes.JobStore(paths).Cleanup();
    if (store.GetAll().Count == 0)
    {
        Console.Error.WriteLine("Note: no SonarQube instance configured – open SonarQube MCP Manager.");
    }
}
catch (Exception ex) when (ex is ConfigurationException or IOException or UnauthorizedAccessException)
{
    // Keep stdout clean; the problem is reported again as a tool error on the first call.
    Console.Error.WriteLine($"Warning: {ex.Message}");
}

await using var manager = new ManagerChannel(new NamedPipeClientTransport(PipeNames.ForCurrentUser()), version: McpSetup.Version);
manager.Start();

var rules = new RuleCache(paths, TimeSpan.FromHours(Math.Max(0, settings.RuleCacheHours)));
var sessions = new SonarSessionFactory(store, settings, rules);
var executor = new ToolExecutor(store, sessions, audit, new PermissionStore(paths), manager);
var options = McpSetup.CreateOptions(executor);

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

var transport = new StdioServerTransport(McpSetup.ServerName, NullLoggerFactory.Instance);
await using var server = McpServer.Create(transport, options, NullLoggerFactory.Instance);
using var monitor = ToolListMonitor.ForServer(executor, paths, server);
manager.ReloadRequested += monitor.Trigger;
manager.ReloadRequested += sessions.ClearCaches;
// Before an update the Manager asks running servers to exit so sonar-mcp.exe can be replaced.
manager.ExitRequested += () =>
{
    Console.Error.WriteLine("SonarQube MCP Manager is installing an update – server is exiting.");
    cts.Cancel();
};

// Detect version and edition of every instance at start (in the background); a change updates
// instances.json and with it the tool list (notifications/tools/list_changed).
_ = Task.Run(async () =>
{
    try
    {
        foreach (var instance in store.GetAll().Where(store.HasToken))
        {
            try
            {
                await sessions.GetAsync(instance, store.GetToken(instance), cts.Token);
            }
            catch (Exception ex) when (ex is SonarApiException or SecretUnreadableException)
            {
                Console.Error.WriteLine($"Instance {instance.Name}: {SecretScrubber.Scrub(ex.Message, null)}");
            }
        }
    }
    catch (Exception ex) when (ex is ConfigurationException or OperationCanceledException or IOException)
    {
    }
});

try
{
    await server.RunAsync(cts.Token);
}
catch (OperationCanceledException)
{
}

return 0;

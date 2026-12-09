using System.Text.Json.Nodes;
using System.Windows.Threading;
using SonarMcp.Core;
using SonarMcp.Core.Audit;
using SonarMcp.Core.Writes;
using WriteResult = SonarMcp.Core.Writes.WriteResult;
using SonarMcp.Core.Caching;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Ipc;
using SonarMcp.Core.Permissions;
using SonarMcp.Core.Sonar;
using SonarMcp.Manager.Core.Clients;
using SonarMcp.Manager.Core.Ipc;
using SonarMcp.Manager.Core.Services;
using SonarMcp.Manager.Core.ViewModels;
using SonarMcp.Manager.Platform;
using SonarMcp.Tests;

namespace SonarMcp.Screenshots;

/// <summary>
/// A complete Manager on a temporary profile, with placeholder data only: instances PROD
/// (sonar.example.local, Enterprise) and LEGACY (9.9 LTA, token expiring), projects SHOP, OPS, LEGACY, user
/// "Max Muster". SonarQube is the in-memory <see cref="FakeSonar"/>; two simulated MCP servers connect over a
/// private named pipe and one of them waits for an approval.
/// </summary>
public sealed class Fixture : IAsyncDisposable
{
    /// <summary>Placeholder token, never a real one.</summary>
    private const string Token = "squ_screenshot0123456789abcdef0123456789abcd";

    private readonly string _dir;
    private readonly List<ManagerChannel> _servers = [];
    private readonly CancellationTokenSource _stop = new();

    private Fixture(string dir, ManagerContext context, string prodId)
    {
        _dir = dir;
        Context = context;
        ProdId = prodId;
    }

    public ManagerContext Context { get; }

    /// <summary>The temporary user profile; shown as <see cref="DisplayProfile"/> in the pictures.</summary>
    public string Profile => Path.Combine(_dir, "profile");

    /// <summary>Placeholder user folder that replaces the temporary profile path in rendered texts.</summary>
    public const string DisplayProfile = @"C:\Users\max.muster";

    /// <summary>Instance PROD (SHOP, OPS, LEGACY).</summary>
    public string ProdId { get; }

    public static async Task<Fixture> CreateAsync(Dispatcher dispatcher)
    {
        var dir = Path.Combine(Path.GetTempPath(), "sonarmcp-screenshots", Guid.NewGuid().ToString("N"));
        var profile = Path.Combine(dir, "profile");
        Directory.CreateDirectory(profile);
        var paths = new AppPaths(Path.Combine(dir, "data"));
        paths.EnsureCreated();

        var env = new ManagerEnvironment
        {
            LocalAppData = Path.Combine(profile, "AppData", "Local"),
            AppData = Path.Combine(profile, "AppData", "Roaming"),
            UserProfile = profile,
            AppDirectory = Path.Combine(profile, "AppData", "Local", "SonarMcp", "current"),
            Version = "1.0.0",
        };
        Directory.CreateDirectory(env.AppDirectory);

        var sonar = FakeSonar.Sample();
        var settings = new ServerSettings();
        var store = new InstanceStore(paths, new PlainProtector());
        var now = DateTimeOffset.Now;
        var prod = new Instance
        {
            Name = "PROD",
            Url = "https://sonar.example.local",
            IsDefault = true,
            TokenExpiresAt = now.AddDays(120),
            ReminderDays = 14,
            Detected = new DetectedServer("10.8.0.100206", "enterprise", now.AddHours(-2)),
        };
        // Phase 2: SHOP may write; OPS is read only (see the permissions below).
        prod.ProjectRights["SHOP"] = new ProjectRights(RightValue.Yes, RightValue.Yes, now.AddHours(-2));
        prod.ProjectRights["OPS"] = new ProjectRights(RightValue.Yes, RightValue.No, now.AddHours(-2));
        store.Save(prod, Token);
        store.Save(new Instance
        {
            Name = "LEGACY",
            Url = "https://sonar-legacy.example.local",
            TokenExpiresAt = now.AddDays(5),
            ReminderDays = 7,
            Detected = new DetectedServer("9.9.8.100196", "community", now.AddDays(-1)),
        }, Token);

        var permissions = new PermissionStore(paths);
        var modes = new PermissionSettings();
        modes.Groups[ToolGroup.Findings] = PermissionMode.Ask;
        modes.ForInstance(prod.Id).Groups[ToolGroup.Findings] = PermissionMode.Allowed;
        modes.ForProject(PermissionSettings.ProjectKey(prod.Id, "OPS")).Tools["sonar_analyze_rule"] = PermissionMode.Ask;
        // Writing switched on for SHOP (Ask) and OPS (Allowed, but the token may only comment there).
        var shop = modes.ForProject(PermissionSettings.ProjectKey(prod.Id, "SHOP"));
        shop.Groups[ToolGroup.Comments] = PermissionMode.Ask;
        shop.Groups[ToolGroup.Status] = PermissionMode.Ask;
        modes.ForProject(PermissionSettings.ProjectKey(prod.Id, "OPS")).Groups[ToolGroup.Status] = PermissionMode.Allowed;
        permissions.Save(modes);

        var audit = new AuditLog(paths);
        SeedLog(audit);
        SeedJob(paths, audit, prod.Id);

        var host = new ManagerHost(new NamedPipeServerTransport(PipeNames.ForCurrentUser()));
        host.Start();

        var clients = new ClientSetupService(env);
        clients.WriteClaudeDesktop();
        clients.WriteEntry(clients.ClaudeCodeConfig, ["mcpServers", ClientSetupService.ServerName], clients.ClaudeDesktopEntry());

        var context = new ManagerContext
        {
            Paths = paths,
            Instances = store,
            Permissions = permissions,
            Audit = audit,
            Host = host,
            Tester = new ConnectionTester(store, settings),
            Projects = new ProjectCatalog(store, new FakeSessions(sonar, settings, new RuleCache(paths, TimeSpan.FromHours(24)))),
            Clients = clients,
            Autostart = new AutostartService(new MemoryRunKey(), env.ManagerExePath),
            Reminders = new ReminderScheduler(paths),
            Environment = env,
            Dialogs = new SilentDialogs(),
            Dispatcher = new WpfDispatcher(dispatcher),
            UpdateStatus = "Updates: up to date",
        };

        var fixture = new Fixture(dir, context, prod.Id);
        await fixture.ConnectServersAsync(host);
        return fixture;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        foreach (var s in _servers)
        {
            await s.DisposeAsync();
        }

        await Context.Host.DisposeAsync();
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static void SeedLog(AuditLog audit)
    {
        var now = DateTimeOffset.Now;
        var calls = new (int MinutesAgo, string Client, string Tool, string Instance, string? Project, AuditOutcome Outcome, string Result, long? Findings, bool Cache, long Ms)[]
        {
            (2, "Claude Code", "sonar_overview", "PROD", null, AuditOutcome.Ok, "OK", 9, false, 640),
            (3, "Claude Code", "sonar_findings_by_rule", "PROD", "SHOP", AuditOutcome.Ok, "OK", 7, false, 820),
            (5, "Claude Code", "sonar_analyze_rule", "PROD", "SHOP", AuditOutcome.Ok, "OK", 4, false, 1240),
            (9, "OpenCode", "sonar_overview", "PROD", "OPS", AuditOutcome.Ok, "OK", 2, true, 40),
            (14, "Claude Code", "sonar_get_finding", "PROD", "SHOP", AuditOutcome.Ok, "OK", 1, false, 450),
            (21, "OpenCode", "sonar_list_branches", "LEGACY", "LEGACY", AuditOutcome.Error, "Branches need Developer Edition or higher", null, false, 180),
            (26, "Claude Code", "sonar_analyze_rule", "PROD", "OPS", AuditOutcome.Denied, "Denied by the user.", null, false, 0),
            (33, "OpenCode", "sonar_findings_by_rule", "PROD", "OPS", AuditOutcome.Ok, "OK", 2, false, 960),
            (55, "Claude Code", "sonar_overview", "PROD", "LEGACY", AuditOutcome.Blocked, "Project LEGACY is hidden – no access", null, false, 0),
            (68, "OpenCode", "sonar_list_instances", "PROD", null, AuditOutcome.Ok, "OK", null, false, 20),
        };
        foreach (var c in calls)
        {
            audit.Append(new AuditRecord
            {
                Time = now.AddMinutes(-c.MinutesAgo),
                Client = c.Client,
                Tool = c.Tool,
                Instance = c.Instance,
                Project = c.Project,
                Outcome = c.Outcome,
                Result = c.Result,
                Findings = c.Findings,
                CacheHit = c.Cache,
                DurationMs = c.Ms,
            });
        }
    }

    /// <summary>Write job j-0419 (17 of 19 findings accepted) with its dry run and execute records.</summary>
    private static void SeedJob(AppPaths paths, AuditLog audit, string prodId)
    {
        var now = DateTimeOffset.Now;
        var findings = Enumerable.Range(1, 19).Select(i => i switch
        {
            4 => new JobFinding($"AZ-{i:000}", "SHOP", WriteResult.Skipped, WriteReasons.Changed, "OPEN"),
            11 => new JobFinding($"AZ-{i:000}", "SHOP", WriteResult.Skipped, WriteReasons.TransitionNotAllowed, "CONFIRMED"),
            _ => new JobFinding($"AZ-{i:000}", "SHOP", WriteResult.Done, null, "OPEN"),
        }).ToList();
        var job = new WriteJob
        {
            JobId = "j-0419",
            Time = now.AddMinutes(-1),
            Client = "Claude Code",
            Tool = "sonar_set_status",
            InstanceId = prodId,
            Instance = "PROD",
            Action = "accept",
            Transition = "accept",
            PreviewId = "p-7f3a9c21",
            Rule = "java:S2077",
            Findings = findings,
        };
        new JobStore(paths).Save(job);
        audit.Append(new AuditRecord
        {
            Time = now.AddMinutes(-4), Client = "Claude Code", Tool = "sonar_set_status", Instance = "PROD", Project = "SHOP",
            Outcome = AuditOutcome.Ok, Result = "OK · preview p-7f3a9c21", Findings = 19, DurationMs = 710, Step = WriteStep.DryRun, PreviewId = job.PreviewId,
        });
        audit.Append(new AuditRecord
        {
            Time = job.Time, Client = "Claude Code", Tool = "sonar_set_status", Instance = "PROD", Project = "SHOP",
            Outcome = AuditOutcome.Ok, Result = "17 done, 2 skipped, 0 failed", Findings = 19, DurationMs = 2310, IsWrite = true,
            Step = WriteStep.Execute, PreviewId = job.PreviewId, JobId = job.JobId, RequestId = "r-7f3a9c21", Done = 17, Skipped = 2, Failed = 0,
        });
    }

    /// <summary>Write approval for the approval window screenshot (accept 19 findings in SHOP).</summary>
    public static ApprovalRequest WriteRequest() => new()
    {
        Client = "Claude Code",
        Tool = "sonar_set_status",
        Instance = "PROD",
        Projects = ["SHOP"],
        Title = "Claude Code wants to accept 19 findings in SHOP",
        Summary = "sonar_set_status java:S2077 · 19 findings",
        FindingCount = 19,
        CreatedAt = DateTimeOffset.Now,
        ExpiresAt = DateTimeOffset.Now.AddMinutes(2),
        ProcessId = Environment.ProcessId,
        Write = new WriteApproval
        {
            Action = "accept",
            ButtonText = "accept 19",
            Count = 19,
            Rule = "java:S2077",
            PreviewId = "p-7f3a9c21",
            PreviewAt = DateTimeOffset.Now.AddMinutes(-3),
            ChangedSince = 0,
            Comment = "[AI-assisted review] Parameters are bound; the query is built from constants only.",
            First = Enumerable.Range(1, 10).Select(i => new ApprovalFinding($"AZ-{i:000}", $"src/main/java/shop/Repo{i}.java", 40 + i, i <= 3 ? "BLOCKER" : "HIGH", "OPEN")).ToList(),
        },
    };

    private async Task ConnectServersAsync(ManagerHost host)
    {
        foreach (var name in new[] { "claude-code", "opencode" })
        {
            var channel = new ManagerChannel(new NamedPipeClientTransport(PipeNames.ForCurrentUser()), version: "1.0.0");
            channel.SetClientName(name);
            channel.Start();
            _servers.Add(channel);
        }

        for (var i = 0; i < 100 && host.Servers.Count < _servers.Count; i++)
        {
            await Task.Delay(100);
        }

        foreach (var s in _servers)
        {
            s.NotifyCall();
        }

        // Left open on purpose: the log page and the approval window show it.
        _ = _servers[0].RequestApprovalAsync(new ApprovalRequest
        {
            Client = "Claude Code",
            Tool = "sonar_analyze_rule",
            Instance = "PROD",
            Projects = ["OPS"],
            Title = "Claude Code wants to read findings with code in OPS",
            Summary = "sonar_analyze_rule java:S2077 · 1 finding",
            CreatedAt = DateTimeOffset.Now,
            ExpiresAt = DateTimeOffset.Now.AddMinutes(2),
            ProcessId = Environment.ProcessId,
        }, _stop.Token);

        for (var i = 0; i < 100 && host.PendingApprovals.Count == 0; i++)
        {
            await Task.Delay(100);
        }
    }

    private sealed class FakeSessions(ISonarClient sonar, ServerSettings settings, RuleCache rules) : ISonarSessionFactory
    {
        private readonly Dictionary<string, SonarSession> _sessions = [];

        public Task<SonarSession> GetAsync(Instance instance, string token, CancellationToken ct)
        {
            if (!_sessions.TryGetValue(instance.Id, out var session))
            {
                _sessions[instance.Id] = session = new SonarSession(instance, sonar, settings, rules);
            }

            return Task.FromResult(session);
        }
    }

    /// <summary>Placeholder tokens only; nothing secret to protect.</summary>
    private sealed class PlainProtector : ISecretProtector
    {
        public byte[] Protect(byte[] plain) => plain;

        public byte[] Unprotect(byte[] blob) => blob;
    }

    private sealed class MemoryRunKey : IRunKey
    {
        private readonly Dictionary<string, string> _values = [];

        public string? Get(string name) => _values.GetValueOrDefault(name);

        public void Set(string name, string value) => _values[name] = value;

        public void Delete(string name) => _values.Remove(name);
    }

    private sealed class SilentDialogs : IDialogs
    {
        public bool Confirm(string title, string message) => false;

        public bool? AskSaveChanges(string message) => null;

        public void Info(string title, string message) => Console.WriteLine($"[info] {title}: {message}");

        public void Error(string title, string message) => Console.Error.WriteLine($"[error] {title}: {message}");

        public string? SaveFile(string title, string defaultName, string filter) => null;

        public string? PickFolder(string title) => null;

        public void OpenUrl(string url)
        {
        }

        public void OpenFolder(string path)
        {
        }

        public void CopyText(string text)
        {
        }
    }
}

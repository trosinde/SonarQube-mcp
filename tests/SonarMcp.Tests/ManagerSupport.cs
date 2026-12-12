using SonarMcp.Core.Audit;
using SonarMcp.Core.Instances;
using SonarMcp.Manager.Core.Clients;
using SonarMcp.Manager.Core.Ipc;
using SonarMcp.Manager.Core.Services;
using SonarMcp.Manager.Core.ViewModels;

namespace SonarMcp.Tests;

internal sealed class FakeDialogs : IDialogs
{
    public bool ConfirmAnswer { get; set; } = true;

    public bool? SaveAnswer { get; set; } = true;

    public string? SavePath { get; set; }

    public string? Folder { get; set; }

    public List<string> Messages { get; } = [];

    public List<string> OpenedUrls { get; } = [];

    public string? Clipboard { get; private set; }

    public bool Confirm(string title, string message)
    {
        Messages.Add("confirm: " + message);
        return ConfirmAnswer;
    }

    public bool? AskSaveChanges(string message)
    {
        Messages.Add("ask: " + message);
        return SaveAnswer;
    }

    public void Info(string title, string message) => Messages.Add("info: " + message);

    public void Error(string title, string message) => Messages.Add("error: " + message);

    public string? SaveFile(string title, string defaultName, string filter) => SavePath;

    public string? PickFolder(string title) => Folder;

    public void OpenUrl(string url) => OpenedUrls.Add(url);

    public void OpenFolder(string path)
    {
    }

    public void CopyText(string text) => Clipboard = text;
}

internal sealed class FakeRunKey : IRunKey
{
    public Dictionary<string, string> Values { get; } = [];

    public string? Get(string name) => Values.GetValueOrDefault(name);

    public void Set(string name, string value) => Values[name] = value;

    public void Delete(string name) => Values.Remove(name);
}

/// <summary>Manager context over the sample instance PROD, with a real pipe host and fakes for the rest.</summary>
internal sealed class ManagerHarness : IAsyncDisposable
{
    public ManagerHarness(FakeHttp? http = null, Action<Instance>? configure = null, TimeProvider? time = null)
    {
        H = new Harness(configure: configure);
        Http = http ?? new FakeHttp()
            .On("api/server/version", "10.8.0.100206")
            .On("api/navigation/global", "{\"edition\":\"enterprise\"}")
            .OnFixture("api/components/search_projects", "components_search_projects.json");
        Profile = System.IO.Path.Combine(H.Paths.Root, "profile");
        Env = new ManagerEnvironment
        {
            LocalAppData = System.IO.Path.Combine(Profile, "Local"),
            AppData = System.IO.Path.Combine(Profile, "Roaming"),
            UserProfile = Profile,
            AppDirectory = System.IO.Path.Combine(Profile, "Local", "SonarMcp", "current"),
        };
        PipeName = "sonarmcp-test-" + Guid.NewGuid().ToString("N")[..12];
        Host = new ManagerHost(new NamedPipeServerTransport(PipeName));
        Host.Start();
        var t = time ?? TimeProvider.System;
        Ctx = new ManagerContext
        {
            Paths = H.Paths,
            Instances = H.Store,
            Permissions = H.Permissions,
            Audit = H.Audit,
            Host = Host,
            Tester = new ConnectionTester(H.Store, H.Settings, t, () => Http),
            Projects = new ProjectCatalog(H.Store, new FakeSessionFactory(H.Sonar, H.Settings, H.Rules, t)),
            Clients = new ClientSetupService(Env, t),
            Autostart = new AutostartService(RunKey, Env.ManagerExePath),
            Reminders = new ReminderScheduler(H.Paths, t),
            Environment = Env,
            Dialogs = Dialogs,
            Time = t,
        };
        Ctx.Navigate = (k, a) => Navigations.Add((k, a));
    }

    public Harness H { get; }

    public FakeHttp Http { get; }

    public string Profile { get; }

    public string PipeName { get; }

    public ManagerEnvironment Env { get; }

    public ManagerHost Host { get; }

    public FakeDialogs Dialogs { get; } = new();

    public FakeRunKey RunKey { get; } = new();

    public ManagerContext Ctx { get; }

    public List<(string Key, string? Arg)> Navigations { get; } = [];

    public void Log(string tool, AuditOutcome outcome, string result, string client = "claude-code", DateTimeOffset? at = null, bool cache = false, long? findings = null, string? requestId = null) =>
        H.Audit.Append(new AuditRecord
        {
            Time = at ?? DateTimeOffset.UtcNow,
            Client = client,
            Tool = tool,
            Instance = "PROD",
            Project = "SHOP",
            Outcome = outcome,
            Result = result,
            DurationMs = 400,
            CacheHit = cache,
            Findings = findings,
            RequestId = requestId,
        });

    public async ValueTask DisposeAsync()
    {
        await Host.DisposeAsync();
        H.Dispose();
    }
}

internal static class Eventually
{
    public static async Task True(Func<bool> condition, int timeoutMs = 5000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > until)
            {
                Assert.Fail("Condition not met in time.");
            }

            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }
}

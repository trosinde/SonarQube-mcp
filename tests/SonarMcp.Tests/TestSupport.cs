using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using SonarMcp.Core;
using SonarMcp.Core.Audit;
using SonarMcp.Core.Caching;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Ipc;
using SonarMcp.Core.Permissions;
using SonarMcp.Core.Sonar;
using SonarMcp.Core.Tools;

namespace SonarMcp.Tests;

/// <summary>Placeholder values only – no real servers or tokens in tests.</summary>
internal static class Fake
{
    public const string Url = "https://sonar.example.local";
    public const string Token = "squ_0123456789abcdef0123456789abcdef01234567";
}

internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sonarmcp-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public AppPaths AppPaths => new(Path);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>Reversible fake for DPAPI; rejects blobs it did not create.</summary>
internal sealed class FakeProtector : ISecretProtector
{
    private static readonly byte[] Magic = "FAKE"u8.ToArray();

    public byte[] Protect(byte[] plain) => [.. Magic, .. plain.Select(b => (byte)(b ^ 0x5A))];

    public byte[] Unprotect(byte[] blob)
    {
        if (blob.Length < Magic.Length || !blob.AsSpan(0, Magic.Length).SequenceEqual(Magic))
        {
            throw new CryptographicException("not ours");
        }

        return blob.Skip(Magic.Length).Select(b => (byte)(b ^ 0x5A)).ToArray();
    }
}

/// <summary>Manager stand-in: answers approvals with a fixed outcome and records the requests.</summary>
internal sealed class FakeManager(ApprovalOutcome outcome) : IManagerChannel
{
    public List<ApprovalRequest> Requests { get; } = [];

    public bool IsPaused { get; set; }

    public TimeSpan ApprovalTimeout => TimeSpan.FromMinutes(2);

    public void SetClientName(string clientName)
    {
    }

    public void NotifyCall()
    {
    }

    public Task<ApprovalOutcome> RequestApprovalAsync(ApprovalRequest request, CancellationToken ct)
    {
        Requests.Add(request);
        return Task.FromResult(outcome);
    }
}

/// <summary>Fixed clock for cache tests.</summary>
internal sealed class ManualTime(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Returns sessions over a <see cref="FakeSonar"/> without HTTP or detection.</summary>
internal sealed class FakeSessionFactory(ISonarClient sonar, ServerSettings settings, RuleCache rules, TimeProvider? time = null) : ISonarSessionFactory
{
    private SonarSession? _session;

    public Task<SonarSession> GetAsync(Instance instance, string token, CancellationToken ct)
    {
        _session ??= new SonarSession(instance, sonar, settings, rules, time);
        _session.Instance = instance;
        return Task.FromResult(_session);
    }
}

/// <summary>One configured instance PROD over the sample data, plus executor and audit access.</summary>
internal sealed class Harness : IDisposable
{
    private readonly TempDir _dir = new();

    public Harness(FakeSonar? sonar = null, ServerSettings? settings = null, IManagerChannel? manager = null, Action<Instance>? configure = null, bool withToken = true, ISonarClient? client = null, TimeProvider? time = null)
    {
        Paths = _dir.AppPaths;
        Store = new InstanceStore(Paths, new FakeProtector());
        Sonar = sonar ?? FakeSonar.Sample();
        Settings = settings ?? new ServerSettings();
        Instance = new Instance
        {
            Name = "PROD",
            Url = Fake.Url,
            IsDefault = true,
            Detected = new DetectedServer((client ?? Sonar).Capabilities.Version, (client ?? Sonar).Capabilities.Edition, DateTimeOffset.UnixEpoch),
        };
        configure?.Invoke(Instance);
        Store.Save(Instance, withToken ? Fake.Token : null);
        Audit = new AuditLog(Paths);
        Permissions = new PermissionStore(Paths);
        Rules = new RuleCache(Paths, TimeSpan.FromHours(24));
        Manager = manager ?? new FakeManager(ApprovalOutcome.ManagerUnavailable);
        Executor = new ToolExecutor(Store, new FakeSessionFactory(client ?? Sonar, Settings, Rules), Audit, Permissions, Manager, time);
    }

    public AppPaths Paths { get; }

    public InstanceStore Store { get; }

    public FakeSonar Sonar { get; }

    public ServerSettings Settings { get; }

    public Instance Instance { get; }

    public AuditLog Audit { get; }

    public PermissionStore Permissions { get; }

    public RuleCache Rules { get; }

    public IManagerChannel Manager { get; }

    public ToolExecutor Executor { get; }

    public Task<ToolCallResult> Call(string tool, object? args = null) =>
        Executor.ExecuteAsync(tool, ToArgs(args), "Claude Code", TestContext.Current.CancellationToken);

    /// <summary>Calls a tool that must succeed and returns (summary line, JSON body).</summary>
    public async Task<(string Summary, JsonNode Body)> Ok(string tool, object? args = null)
    {
        var r = await Call(tool, args);
        Assert.False(r.IsError, r.Text);
        var newline = r.Text.IndexOf('\n');
        return (r.Text[..newline], JsonNode.Parse(r.Text[(newline + 1)..])!);
    }

    public async Task<string> Error(string tool, object? args = null)
    {
        var r = await Call(tool, args);
        Assert.True(r.IsError, r.Text);
        return r.Text;
    }

    public IReadOnlyList<AuditRecord> Records() => Audit.Read(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

    public static IReadOnlyDictionary<string, JsonElement>? ToArgs(object? args) =>
        args is null ? null : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(JsonSerializer.Serialize(args));

    public void Dispose() => _dir.Dispose();
}

internal sealed record RecordedRequest(string Url, string? Authorization);

/// <summary>Routes GET requests by URL substring to canned responses (contract tests of <see cref="SonarClient"/>).</summary>
internal sealed class FakeHttp : HttpMessageHandler
{
    private readonly List<(string Match, Queue<(HttpStatusCode Status, string Body, TimeSpan? RetryAfter)> Responses)> _routes = [];

    public List<RecordedRequest> Requests { get; } = [];

    public FakeHttp On(string match, string body, HttpStatusCode status = HttpStatusCode.OK, TimeSpan? retryAfter = null)
    {
        var route = _routes.FirstOrDefault(r => r.Match == match);
        if (route.Responses is null)
        {
            route = (match, new Queue<(HttpStatusCode, string, TimeSpan?)>());
            _routes.Add(route);
        }

        route.Responses.Enqueue((status, body, retryAfter));
        return this;
    }

    public FakeHttp OnFixture(string match, string fixture) => On(match, Fixtures.Read(fixture));

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Assert.Equal(HttpMethod.Get, request.Method);
        var url = request.RequestUri!.ToString();
        Requests.Add(new RecordedRequest(url, request.Headers.Authorization?.ToString()));
        var route = _routes.FirstOrDefault(r => url.Contains(r.Match, StringComparison.Ordinal));
        if (route.Responses is null)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"errors\":[{\"msg\":\"no route\"}]}") });
        }

        var (status, body, retry) = route.Responses.Count > 1 ? route.Responses.Dequeue() : route.Responses.Peek();
        var response = new HttpResponseMessage(status) { Content = new StringContent(body) };
        if (retry is not null)
        {
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(retry.Value);
        }

        return Task.FromResult(response);
    }
}

internal static class Fixtures
{
    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", name));
}

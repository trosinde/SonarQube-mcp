using SonarMcp.Core.Ipc;
using SonarMcp.Manager.Core.Services;
using SonarMcp.Manager.Core.ViewModels;

namespace SonarMcp.Tests;

internal sealed class FakeUpdateBackend : IUpdateBackend
{
    public bool IsInstalled { get; set; } = true;

    public string? Available { get; set; }

    public Exception? Fail { get; set; }

    public int Applied { get; private set; }

    public Task<string?> CheckAsync(CancellationToken ct) =>
        Fail is not null ? Task.FromException<string?>(Fail) : Task.FromResult(Available);

    public Task ApplyAsync(Action<int>? progress, CancellationToken ct)
    {
        Applied++;
        return Task.CompletedTask;
    }
}

public class UpdaterStatusTests
{
    [Theory]
    [InlineData("0.3.0-rc.1", true)]
    [InlineData("1.2.0-beta", true)]
    [InlineData("1.2.0", false)]
    [InlineData("", false)]
    public void Prerelease_installation_follows_prereleases(string installed, bool expected)
    {
        Assert.Equal(expected, UpdateSettings.IncludePrereleases(installed));
    }

    [Fact]
    public void Running_manager_checks_every_six_hours()
    {
        Assert.Equal(TimeSpan.FromHours(6), UpdateSettings.CheckInterval);
    }

    [Fact]
    public void Portable_never_offers_updates()
    {
        var s = new UpdateService(new FakeUpdateBackend { Available = "2.0.1" }, isInstalled: false);
        Assert.Equal("Updates: off", s.StatusText);
        Assert.False(s.CanApply);
    }

    [Fact]
    public void Installed_without_source()
    {
        Assert.Equal("Updates: not configured", new UpdateService(null, isInstalled: true).StatusText);
    }

    [Fact]
    public async Task Up_to_date_and_available()
    {
        var backend = new FakeUpdateBackend();
        var s = new UpdateService(backend, isInstalled: true);
        await s.CheckAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Updates: up to date", s.StatusText);

        backend.Available = "2.0.1";
        await s.CheckAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Update available (2.0.1)", s.StatusText);
        Assert.True(s.CanApply);
    }

    [Fact]
    public async Task Apply_only_after_check_and_asks_servers_to_exit_first()
    {
        var backend = new FakeUpdateBackend { Available = "2.0.1" };
        var order = new List<string>();
        var s = new UpdateService(backend, true, () =>
        {
            order.Add("exit-servers");
            return Task.CompletedTask;
        });

        await s.ApplyAsync(ct: TestContext.Current.CancellationToken);
        Assert.Equal(0, backend.Applied);

        await s.CheckAsync(TestContext.Current.CancellationToken);
        await s.ApplyAsync(ct: TestContext.Current.CancellationToken);
        Assert.Equal(1, backend.Applied);
        Assert.Equal(["exit-servers"], order);
    }

    [Fact]
    public async Task Servers_still_running_abort_the_update()
    {
        var backend = new FakeUpdateBackend { Available = "2.0.1" };
        var s = new UpdateService(backend, true, () => throw new InvalidOperationException("1 MCP servers are still running"));
        await s.CheckAsync(TestContext.Current.CancellationToken);
        await s.ApplyAsync(ct: TestContext.Current.CancellationToken);
        Assert.Equal(UpdateState.Failed, s.State);
        Assert.Equal(0, backend.Applied);
        Assert.Contains("still running", s.Error);
    }

    [Fact]
    public async Task Check_error_is_shown()
    {
        var s = new UpdateService(new FakeUpdateBackend { Fail = new HttpRequestException("offline") }, true);
        await s.CheckAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Updates: error", s.StatusText);
    }

    [Fact]
    public async Task Footer_follows_update_service_and_update_needs_confirmation()
    {
        var backend = new FakeUpdateBackend { Available = "1.0.1" };
        await using var m = new ManagerHarness();
        var c = m.Ctx;
        var ctx = new ManagerContext
        {
            Paths = c.Paths, Instances = c.Instances, Permissions = c.Permissions, Audit = c.Audit, Host = c.Host,
            Tester = c.Tester, Projects = c.Projects, Clients = c.Clients, Autostart = c.Autostart, Reminders = c.Reminders,
            Environment = c.Environment, Dialogs = c.Dialogs,
            Updates = new UpdateService(backend, true),
        };
        var main = new MainViewModel(ctx);
        Assert.Equal($"v{m.Env.Version} · Updates: up to date", main.FooterVersion);

        await ctx.Updates.CheckAsync(TestContext.Current.CancellationToken);
        Assert.Equal($"v{m.Env.Version} · Update available (1.0.1)", main.FooterVersion);
        Assert.True(main.CanUpdate);

        m.Dialogs.ConfirmAnswer = false;
        await main.UpdateCommand.ExecuteAsync();
        Assert.Equal(0, backend.Applied);

        m.Dialogs.ConfirmAnswer = true;
        await main.UpdateCommand.ExecuteAsync();
        Assert.Equal(1, backend.Applied);
    }

    [Fact]
    public async Task Exit_request_reaches_servers_and_host_waits()
    {
        await using var m = new ManagerHarness();
        var channel = new ManagerChannel(new NamedPipeClientTransport(m.PipeName), TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(100));
        var exited = false;
        channel.ExitRequested += () =>
        {
            exited = true;
            _ = channel.DisposeAsync().AsTask(); // a real server ends its process here
        };
        channel.Start();
        await Eventually.True(() => m.Host.Servers.Count == 1);

        var left = await m.Host.RequestServersExitAsync(TimeSpan.FromSeconds(5));
        Assert.True(exited);
        Assert.Equal(0, left);
    }

    [Fact]
    public void Updates_come_from_github_releases_unless_update_json_says_otherwise()
    {
        var paths = new SonarMcp.Core.AppPaths(Directory.CreateTempSubdirectory("sonarmcp-upd").FullName);
        Assert.Equal("github:trosinde/SonarQube-mcp", UpdateSettings.Load(paths).Source);
        File.WriteAllText(Path.Combine(paths.Root, "update.json"), """{ "source": "", "checkOnStart": false }""");
        var custom = UpdateSettings.Load(paths);
        Assert.Equal("", custom.Source);
        Assert.False(custom.CheckOnStart);
    }
}

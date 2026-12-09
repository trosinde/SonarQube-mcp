using SonarMcp.Core.Instances;
using SonarMcp.Server;

namespace SonarMcp.Tests;

public sealed class InstanceCommandTests : IDisposable
{
    private readonly TempDir _dir = new();

    private async Task<(int Code, string Out, string Err)> Run(InstanceStore store, string input, FakeHttp? http, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var code = await InstanceCommand.RunAsync(["instance", .. args], store, new ServerSettings(), new StringReader(input), output, error,
            http is null ? null : () => http, ct: TestContext.Current.CancellationToken, permissions: new SonarMcp.Core.Permissions.PermissionStore(_dir.AppPaths));
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public async Task Add_test_list_hide_remove()
    {
        var store = new InstanceStore(_dir.AppPaths, new FakeProtector());
        var (code, _, _) = await Run(store, Fake.Token + "\n", null, "add", "PROD", Fake.Url);
        Assert.Equal(0, code);
        Assert.True(store.Find("PROD")!.IsDefault);

        if (!OperatingSystem.IsWindows())
        {
            store.SetToken(store.Find("PROD")!, Fake.Token);
        }

        var http = new FakeHttp()
            .On("api/server/version", "10.8.0.100206")
            .On("api/navigation/global", "{\"edition\":\"developer\"}")
            .OnFixture("api/components/search_projects", "components_search_projects.json");
        (code, var output, var err) = await Run(store, "", http, "test", "PROD");
        Assert.True(code == 0, err);
        Assert.Contains("SonarQube 10.8.0.100206, edition developer", output);
        Assert.Contains("Projects the token can browse: 2", output);
        Assert.DoesNotContain(Fake.Token, output);
        Assert.Equal("developer", store.Find("PROD")!.Detected!.Edition);

        (_, output, _) = await Run(store, "", null, "list");
        Assert.Contains("PROD (default)", output);
        Assert.Contains("token stored", output);

        await Run(store, "", null, "hide", "PROD", "SHOP");
        Assert.Equal(["SHOP"], store.Find("PROD")!.HiddenProjects);
        await Run(store, "", null, "unhide", "PROD", "shop");
        Assert.Empty(store.Find("PROD")!.HiddenProjects);

        (code, output, _) = await Run(store, "", null, "write", "PROD", "SHOP", "ask");
        Assert.Equal(0, code);
        Assert.Contains("Writing in SHOP on PROD is Ask", output);
        var modes = new SonarMcp.Core.Permissions.PermissionStore(_dir.AppPaths).Get();
        var shop = modes.Projects[SonarMcp.Core.Permissions.PermissionSettings.ProjectKey(store.Find("PROD")!.Id, "SHOP")];
        Assert.Equal(SonarMcp.Core.Permissions.PermissionMode.Ask, shop.Groups[SonarMcp.Core.ToolGroup.Status]);
        Assert.Equal(SonarMcp.Core.Permissions.PermissionMode.Ask, shop.Groups[SonarMcp.Core.ToolGroup.Comments]);
        (code, _, _) = await Run(store, "", null, "write", "PROD", "SHOP", "blocked");
        Assert.Equal(0, code);
        (code, _, _) = await Run(store, "", null, "write", "PROD", "SHOP", "maybe");
        Assert.Equal(2, code);

        (code, _, _) = await Run(store, "", null, "remove", "PROD");
        Assert.Equal(0, code);
        Assert.Empty(store.GetAll());
    }

    [Fact]
    public async Task Unknown_verb_prints_usage()
    {
        var store = new InstanceStore(_dir.AppPaths, new FakeProtector());
        var (code, _, err) = await Run(store, "", null, "frobnicate");
        Assert.Equal(2, code);
        Assert.Contains("sonar-mcp instance add", err);
    }

    public void Dispose() => _dir.Dispose();
}

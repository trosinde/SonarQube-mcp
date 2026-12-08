using SonarMcp.Core;
using SonarMcp.Core.Instances;

namespace SonarMcp.Tests;

public sealed class InstanceStoreTests : IDisposable
{
    private readonly TempDir _dir = new();

    private InstanceStore Store() => new(_dir.AppPaths, new FakeProtector());

    [Fact]
    public void Token_is_stored_encrypted_and_never_in_instances_json()
    {
        var store = Store();
        var i = new Instance { Name = "PROD", Url = Fake.Url + "/" };
        store.Save(i, Fake.Token);

        Assert.Equal(Fake.Token, store.GetToken(store.Find("prod")!));
        Assert.DoesNotContain(Fake.Token, File.ReadAllText(_dir.AppPaths.InstancesFile));
        var blob = File.ReadAllBytes(_dir.AppPaths.SecretFile(i.Id));
        Assert.DoesNotContain(Fake.Token, System.Text.Encoding.UTF8.GetString(blob));
        Assert.Equal(Fake.Url, store.Find(null)!.Url);
    }

    [Fact]
    public void Plain_http_needs_explicit_confirmation()
    {
        var store = Store();
        var ex = Assert.Throws<ConfigurationException>(() => store.Save(new Instance { Name = "TEST", Url = "http://sonar.example.local" }, null));
        Assert.Contains("--allow-http", ex.Message);
        store.Save(new Instance { Name = "TEST", Url = "http://sonar.example.local", AllowHttp = true }, null);
    }

    [Fact]
    public void Missing_token_says_what_to_do()
    {
        var store = Store();
        store.Save(new Instance { Name = "PROD", Url = Fake.Url }, null);
        var ex = Assert.Throws<SecretUnreadableException>(() => store.GetToken(store.Find("PROD")!));
        Assert.Contains("PROD", ex.Message);
        Assert.Contains("set-token", ex.Message);
    }

    [Fact]
    public void Environment_token_is_used_when_nothing_is_stored()
    {
        var store = Store();
        store.Save(new Instance { Name = "CI-1", Url = Fake.Url }, null);
        var instance = store.Find("CI-1")!;
        Assert.Equal("SONARMCP_TOKEN_CI_1", InstanceStore.TokenVariable(instance));
        Environment.SetEnvironmentVariable("SONARMCP_TOKEN_CI_1", Fake.Token);
        try
        {
            Assert.True(store.HasToken(instance));
            Assert.Equal(Fake.Token, store.GetToken(instance));
        }
        finally
        {
            Environment.SetEnvironmentVariable("SONARMCP_TOKEN_CI_1", null);
        }
    }

    [Fact]
    public void Only_one_default_and_single_instance_is_implicit_default()
    {
        var store = Store();
        store.Save(new Instance { Name = "A", Url = Fake.Url }, null);
        Assert.Equal("A", store.Find(null)!.Name);
        store.Save(new Instance { Name = "B", Url = Fake.Url, IsDefault = true }, null);
        store.Save(new Instance { Name = "C", Url = Fake.Url, IsDefault = true }, null);
        Assert.Equal("C", store.Find(null)!.Name);
        Assert.Single(store.GetAll(), i => i.IsDefault);
        Assert.Throws<ConfigurationException>(() => store.Save(new Instance { Name = "c", Url = Fake.Url }, null));
    }

    [Fact]
    public void Remove_deletes_the_token()
    {
        var store = Store();
        var i = new Instance { Name = "PROD", Url = Fake.Url };
        store.Save(i, Fake.Token);
        Assert.True(store.Remove("prod"));
        Assert.False(File.Exists(_dir.AppPaths.SecretFile(i.Id)));
    }

    [Fact]
    public void Scrubber_removes_sonar_tokens_and_auth_headers()
    {
        var text = $"failed with {Fake.Token} and Authorization: Basic c3F1XzAxMjM0NTY3ODk=";
        var clean = SecretScrubber.Scrub(text, null);
        Assert.DoesNotContain(Fake.Token, clean);
        Assert.DoesNotContain("c3F1XzAxMjM0NTY3ODk=", clean);
    }

    public void Dispose() => _dir.Dispose();
}

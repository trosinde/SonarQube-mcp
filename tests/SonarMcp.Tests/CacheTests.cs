using SonarMcp.Core.Caching;
using SonarMcp.Core.Sonar;

namespace SonarMcp.Tests;

public sealed class CacheTests
{
    [Fact]
    public async Task Ttl_cache_shares_loads_and_expires()
    {
        var time = new ManualTime(DateTimeOffset.UnixEpoch);
        var cache = new TtlCache<string, int>(TimeSpan.FromMinutes(5), time);
        var loads = 0;
        Task<int> Load(CancellationToken _) => Task.FromResult(++loads);
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(1, await cache.GetAsync("a", Load, ct));
        Assert.Equal(1, await cache.GetAsync("a", Load, ct));
        time.Now += TimeSpan.FromMinutes(6);
        Assert.Equal(2, await cache.GetAsync("a", Load, ct));
        Assert.Equal(1, cache.Hits);
    }

    [Fact]
    public async Task Ttl_cache_does_not_keep_failures()
    {
        var cache = new TtlCache<string, int>(TimeSpan.FromMinutes(5));
        var ct = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.GetAsync("a", _ => throw new InvalidOperationException(), ct));
        Assert.Equal(7, await cache.GetAsync("a", _ => Task.FromResult(7), ct));
    }

    [Fact]
    public async Task Rule_cache_is_a_file_shared_across_sessions_with_lifetime()
    {
        using var dir = new TempDir();
        var time = new ManualTime(DateTimeOffset.UnixEpoch);
        var loads = 0;
        Task<RuleInfo> Load(CancellationToken _)
        {
            loads++;
            return Task.FromResult(new RuleInfo { Key = "java:S1", Name = "Rule", Impacts = [new IssueImpact(Category.Security, "HIGH")] });
        }

        var ct = TestContext.Current.CancellationToken;
        var (_, hit1) = await new RuleCache(dir.AppPaths, TimeSpan.FromHours(24), time).GetAsync(Fake.Url, "java:S1", Load, ct);
        var (rule, hit2) = await new RuleCache(dir.AppPaths, TimeSpan.FromHours(24), time).GetAsync(Fake.Url, "java:S1", Load, ct);
        Assert.False(hit1);
        Assert.True(hit2);
        Assert.Equal(Category.Security, rule.Impacts.Single().Category);
        time.Now += TimeSpan.FromHours(25);
        await new RuleCache(dir.AppPaths, TimeSpan.FromHours(24), time).GetAsync(Fake.Url, "java:S1", Load, ct);
        Assert.Equal(2, loads);
        Assert.Equal(1, new RuleCache(dir.AppPaths, TimeSpan.FromHours(24)).Clear());
    }
}

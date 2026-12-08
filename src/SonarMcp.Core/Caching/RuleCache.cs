using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SonarMcp.Core.Infrastructure;
using SonarMcp.Core.Sonar;

namespace SonarMcp.Core.Caching;

/// <summary>
/// Rule descriptions as files under cache\rules\, shared by all AI sessions of the user.
/// One folder per instance URL (rule texts and custom rules differ between servers).
/// </summary>
public sealed class RuleCache(AppPaths paths, TimeSpan lifetime, TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    private sealed record Stored(DateTimeOffset CachedAt, RuleInfo Rule);

    public async Task<(RuleInfo Rule, bool Hit)> GetAsync(string instanceUrl, string ruleKey, Func<CancellationToken, Task<RuleInfo>> load, CancellationToken ct)
    {
        var file = FileFor(instanceUrl, ruleKey);
        if (TryRead(file) is { } stored && _time.GetUtcNow() - stored.CachedAt < lifetime)
        {
            return (stored.Rule, true);
        }

        var rule = await load(ct).ConfigureAwait(false);
        try
        {
            FileUtil.WriteAllTextAtomic(file, JsonSerializer.Serialize(new Stored(_time.GetUtcNow(), rule), Json.Compact));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The cache is an optimisation only.
        }

        return (rule, false);
    }

    /// <summary>Deletes all cached rule texts ("Clear cache" in the Manager).</summary>
    public int Clear()
    {
        if (!Directory.Exists(paths.RuleCacheDirectory))
        {
            return 0;
        }

        var n = 0;
        foreach (var f in Directory.EnumerateFiles(paths.RuleCacheDirectory, "*.json", SearchOption.AllDirectories))
        {
            try
            {
                File.Delete(f);
                n++;
            }
            catch (IOException)
            {
            }
        }

        return n;
    }

    internal string FileFor(string instanceUrl, string ruleKey)
    {
        var folder = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(instanceUrl.TrimEnd('/').ToLowerInvariant())), 0, 8);
        var name = new string(ruleKey.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_').ToArray());
        return Path.Combine(paths.RuleCacheDirectory, folder, name + ".json");
    }

    private static Stored? TryRead(string file)
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<Stored>(File.ReadAllText(file), Json.Compact) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

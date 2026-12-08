namespace SonarMcp.Tests;

/// <summary>Phase 1 is read only: no code may call a writing endpoint or HTTP verb.</summary>
public sealed class ReadOnlyGuardTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SonarMcp.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("SonarMcp.sln not found above the test output.");
    }

    [Fact]
    public void No_source_calls_writing_endpoints_or_verbs()
    {
        var src = Path.Combine(RepoRoot(), "src");
        string[] forbidden = ["api/issues/add_comment", "api/issues/do_transition", "api/issues/bulk_change", "api/issues/set_", "PostAsync", "PutAsync", "DeleteAsync", "PatchAsync", "HttpMethod.Post", "HttpMethod.Put", "HttpMethod.Delete"];
        var hits = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => forbidden.Where(w => File.ReadAllText(f).Contains(w, StringComparison.Ordinal)).Select(w => $"{Path.GetFileName(f)}: {w}"))
            .ToList();
        Assert.Empty(hits);
    }
}

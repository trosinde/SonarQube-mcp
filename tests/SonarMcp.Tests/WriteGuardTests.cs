namespace SonarMcp.Tests;

/// <summary>
/// Writing requests live in one file: Sonar/SonarWriter.cs (used by sonar_comment, sonar_set_status
/// and the Manager's Undo). No other source may call a writing endpoint or HTTP verb, and no file
/// may use api/issues/set_* (severity, assignee, tags ...).
/// </summary>
public sealed class WriteGuardTests
{
    internal const string WriterFile = "SonarWriter.cs";

    private static readonly string[] WritingWords =
        ["api/issues/add_comment", "api/issues/do_transition", "api/issues/bulk_change", "PostAsync", "PutAsync", "DeleteAsync", "PatchAsync", "HttpMethod.Post", "HttpMethod.Put", "HttpMethod.Delete", "HttpMethod.Patch"];

    private const string NeverAllowed = "api/issues/set_";

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SonarMcp.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("SonarMcp.slnx not found above the test output.");
    }

    /// <summary>Violations in the given source files as "file: word".</summary>
    internal static IReadOnlyList<string> Violations(IEnumerable<string> files)
    {
        var hits = new List<string>();
        foreach (var f in files)
        {
            var text = File.ReadAllText(f);
            var name = Path.GetFileName(f);
            if (text.Contains(NeverAllowed, StringComparison.Ordinal))
            {
                hits.Add($"{name}: {NeverAllowed}");
            }

            if (name != WriterFile)
            {
                hits.AddRange(WritingWords.Where(w => text.Contains(w, StringComparison.Ordinal)).Select(w => $"{name}: {w}"));
            }
        }

        return hits;
    }

    private static IEnumerable<string> SourceFiles() =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    [Fact]
    public void Only_SonarWriter_sends_writing_requests()
    {
        Assert.Empty(Violations(SourceFiles()));
    }

    [Fact]
    public void SonarWriter_exists_once_in_Core()
    {
        var writers = SourceFiles().Where(f => Path.GetFileName(f) == WriterFile).ToList();
        var single = Assert.Single(writers);
        Assert.Contains($"SonarMcp.Core{Path.DirectorySeparatorChar}Sonar{Path.DirectorySeparatorChar}", single, StringComparison.Ordinal);
    }

    [Fact]
    public void Guard_finds_a_planted_post_and_set_endpoints()
    {
        using var dir = new TempDir();
        var planted = Path.Combine(dir.Path, "FindingTools.cs");
        File.WriteAllText(planted, "await http.PostAsync(\"api/issues/do_transition\", content);");
        var writer = Path.Combine(dir.Path, WriterFile);
        File.WriteAllText(writer, "Post(\"api/issues/add_comment\"); Post(\"api/issues/set_severity\");");

        var hits = Violations([planted, writer]);

        Assert.Contains("FindingTools.cs: PostAsync", hits);
        Assert.Contains("FindingTools.cs: api/issues/do_transition", hits);
        Assert.Contains("SonarWriter.cs: api/issues/set_", hits);
        Assert.DoesNotContain("SonarWriter.cs: api/issues/add_comment", hits);
    }
}

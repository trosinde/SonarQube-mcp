namespace SonarSimulator;

/// <summary>An impact in MQR terms: SECURITY / RELIABILITY / MAINTAINABILITY × BLOCKER … INFO.</summary>
public sealed record SimImpact(string Quality, string Severity);

/// <summary>
/// A finding. <see cref="IssueStatus"/> is the 10.4+ status (OPEN, CONFIRMED, FIXED, ACCEPTED, FALSE_POSITIVE);
/// older views (status/resolution, type/severity) are derived from it.
/// </summary>
public sealed record SimIssue(
    string Key,
    string Project,
    string File,
    int Line,
    string Rule,
    string Message,
    IReadOnlyList<SimImpact> Impacts,
    string IssueStatus = "OPEN",
    string? Branch = null,
    string? PullRequest = null,
    string UpdateDate = "2026-11-20T10:01:00+0000")
{
    public string Component => Project + ":" + File;

    public bool IsOpen => IssueStatus is "OPEN" or "CONFIRMED";

    public string LegacyType => Impacts[0].Quality switch
    {
        "SECURITY" => "VULNERABILITY",
        "RELIABILITY" => "BUG",
        _ => "CODE_SMELL",
    };

    public string LegacySeverity => Impacts[0].Severity switch
    {
        "BLOCKER" => "BLOCKER",
        "HIGH" => "CRITICAL",
        "MEDIUM" => "MAJOR",
        "LOW" => "MINOR",
        _ => "INFO",
    };

    public string Status => IssueStatus switch
    {
        "OPEN" => "OPEN",
        "CONFIRMED" => "CONFIRMED",
        "FIXED" => "CLOSED",
        _ => "RESOLVED",
    };

    public string? Resolution => IssueStatus switch
    {
        "FIXED" => "FIXED",
        "ACCEPTED" => "WONTFIX",
        "FALSE_POSITIVE" => "FALSE-POSITIVE",
        _ => null,
    };
}

public sealed record SimProject(string Key, string Name, string? AnalysisDate);

public sealed record SimRule(string Key, string Name, string Language, string LanguageName, IReadOnlyList<SimImpact> Impacts, IReadOnlyList<(string Key, string Html)> Sections);

public sealed record SimComment(string Login, string Markdown, string CreatedAt);

public sealed record SimChange(string User, string UserName, string CreatedAt, string Field, string? OldValue, string? NewValue);

/// <summary>The fixed sample data of the simulator. Names and keys are placeholders.</summary>
public sealed class SimData
{
    public const string Analysed = "2026-12-01T08:00:00+0000";

    public List<SimProject> Projects { get; } = [];

    public List<SimIssue> Issues { get; } = [];

    public Dictionary<string, SimRule> Rules { get; } = [];

    /// <summary>component → source lines (1-based by index + 1).</summary>
    public Dictionary<string, string[]> Sources { get; } = [];

    public Dictionary<string, List<SimComment>> Comments { get; } = [];

    public Dictionary<string, List<SimChange>> Changelogs { get; } = [];

    /// <summary>project → non-main branches.</summary>
    public Dictionary<string, List<string>> Branches { get; } = [];

    /// <summary>project → pull request keys.</summary>
    public Dictionary<string, List<string>> PullRequests { get; } = [];

    public static SimData Sample(int bulkIssues = 0)
    {
        var d = new SimData();
        d.Projects.AddRange([
            new SimProject("SHOP", "Web Shop", Analysed),
            new SimProject("OPS", "Operations Tools", "2026-11-30T08:00:00+0000"),
            new SimProject("LEGACY", "Legacy Tool", null),
        ]);

        const string db = "src/main/java/shop/Db.java";
        const string repo = "src/main/java/shop/Repo.java";
        const string svc = "src/main/java/shop/Service.java";
        const string main = "src/main/java/ops/Main.java";
        SimImpact[] sql = [new("SECURITY", "BLOCKER")];
        SimImpact[] dup = [new("MAINTAINABILITY", "LOW")];

        d.Issues.AddRange([
            new("AX1", "SHOP", db, 10, "java:S2077", "Make sure using a dynamically formatted SQL query is safe here.", sql),
            new("AX2", "SHOP", db, 40, "java:S2077", "Make sure using a dynamically formatted SQL query is safe here.", sql),
            new("AX3", "SHOP", repo, 5, "java:S2077", "Make sure using a dynamically formatted SQL query is safe here.", [new("SECURITY", "HIGH")]),
            new("AX4", "SHOP", db, 12, "java:S1192", "Define a constant instead of duplicating this literal \"orders\" 3 times.", dup),
            new("AX5", "SHOP", svc, 7, "java:S2259", "A \"NullPointerException\" could be thrown; \"order\" is nullable here.", [new("RELIABILITY", "HIGH"), new("MAINTAINABILITY", "MEDIUM")]),
            new("AX6", "SHOP", db, 30, "java:S1192", "Define a constant instead of duplicating this literal \"id\" 4 times.", dup, IssueStatus: "FIXED"),
            new("AX7", "SHOP", db, 10, "java:S2077", "Make sure using a dynamically formatted SQL query is safe here.", sql, Branch: "develop"),
            new("AX8", "SHOP", svc, 15, "java:S1135", "Complete the task associated to this \"TODO\" comment.", [new("MAINTAINABILITY", "INFO")], IssueStatus: "CONFIRMED"),
            new("AX9", "SHOP", svc, 20, "java:S1192", "Define a constant instead of duplicating this literal \"status\" 3 times.", dup, IssueStatus: "ACCEPTED"),
            new("AXP1", "SHOP", db, 44, "java:S2077", "Make sure using a dynamically formatted SQL query is safe here.", [new("SECURITY", "HIGH")], PullRequest: "17"),
            new("BX1", "OPS", main, 3, "java:S2077", "Make sure using a dynamically formatted SQL query is safe here.", sql),
            new("BX2", "OPS", main, 20, "java:S1192", "Define a constant instead of duplicating this literal \"host\" 3 times.", dup),
        ]);

        d.Rules["java:S2077"] = new("java:S2077", "Formatting SQL queries is security-sensitive", "java", "Java", [new("SECURITY", "HIGH")],
        [
            ("root_cause", "<p>Formatted SQL queries can be difficult to maintain and debug and can increase the risk of SQL injection.</p>"),
            ("how_to_fix", "<p>Use parameterized queries.</p><pre>PreparedStatement ps = con.prepareStatement(\"SELECT * FROM orders WHERE id = ?\");</pre>"),
        ]);
        d.Rules["java:S1192"] = new("java:S1192", "String literals should not be duplicated", "java", "Java", [new("MAINTAINABILITY", "LOW")],
            [("default", "<p>Duplicated string literals make refactoring error-prone. Use a constant.</p>")]);
        d.Rules["java:S2259"] = new("java:S2259", "Null pointers should not be dereferenced", "java", "Java", [new("RELIABILITY", "HIGH")],
            [("root_cause", "<p>A reference to <code>null</code> should never be dereferenced.</p>")]);
        d.Rules["java:S1135"] = new("java:S1135", "Track uses of \"TODO\" tags", "java", "Java", [new("MAINTAINABILITY", "INFO")],
            [("default", "<p>TODO tags are used to remind of work still to do.</p>")]);
        d.Rules["py:S1481"] = new("py:S1481", "Unused local variables should be removed", "py", "Python", [new("MAINTAINABILITY", "LOW")],
            [("default", "<p>An unused local variable is dead code.</p>")]);

        d.Sources["SHOP:" + db] = Lines(50, new()
        {
            [1] = "package shop;",
            [9] = "    public List<Order> find(String id) {",
            [10] = "        String q = \"SELECT * FROM orders WHERE id = \" + id;",
            [11] = "        return run(q);",
            [12] = "    } // \"orders\" \"orders\" \"orders\"",
            [40] = "        stmt.execute(\"DELETE FROM orders WHERE id = \" + id);",
            [44] = "        stmt.execute(\"UPDATE orders SET state = '\" + state + \"'\");",
        });
        d.Sources["SHOP:" + repo] = Lines(20, new() { [5] = "        return jdbc.query(\"SELECT * FROM \" + table);" });
        d.Sources["SHOP:" + svc] = Lines(30, new() { [7] = "        return order.total();", [15] = "        // TODO handle refunds", [20] = "        log(\"status\", \"status\", \"status\");" });
        d.Sources["OPS:" + main] = Lines(25, new() { [3] = "        db.exec(\"DROP TABLE \" + args[0]);", [20] = "        connect(\"host\"); check(\"host\"); close(\"host\");" });

        d.Comments["AX1"] = [new("max.muster", "Checked with the team – input comes from a **trusted** source.", "2026-11-20T10:00:00+0000")];
        d.Changelogs["AX1"] = [new("max.muster", "Max Muster", "2026-11-20T10:01:00+0000", "issueStatus", "OPEN", "CONFIRMED"), new("max.muster", "Max Muster", "2026-11-21T09:00:00+0000", "issueStatus", "CONFIRMED", "OPEN")];

        d.Branches["SHOP"] = ["develop"];
        d.Branches["OPS"] = [];
        d.PullRequests["SHOP"] = ["17"];

        if (bulkIssues > 0)
        {
            d.Projects.Add(new SimProject("BULK", "Bulk Data", Analysed));
            var severities = new[] { "LOW", "MEDIUM", "HIGH" };
            for (var i = 0; i < bulkIssues; i++)
            {
                var file = $"bulk/module{i / 100:D3}.py";
                d.Issues.Add(new($"BK{i:D5}", "BULK", file, i % 100 + 1, "py:S1481", $"Remove the unused local variable \"v{i}\".",
                    [new("MAINTAINABILITY", severities[i % 3])]));
            }
        }

        return d;
    }

    /// <summary>Source of a component; unknown files get generated lines.</summary>
    public string[] Source(string component) =>
        Sources.TryGetValue(component, out var s) ? s : Lines(120, []);

    private static string[] Lines(int count, Dictionary<int, string> known) =>
        Enumerable.Range(1, count).Select(n => known.TryGetValue(n, out var code) ? code : $"        step{n}();").ToArray();
}

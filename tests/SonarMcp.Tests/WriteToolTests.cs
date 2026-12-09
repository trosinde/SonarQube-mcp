using System.Text.Json.Nodes;
using SonarMcp.Core;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Ipc;
using SonarMcp.Core.Permissions;
using SonarMcp.Core.Sonar;
using SonarMcp.Core.Writes;

namespace SonarMcp.Tests;

public sealed class WriteToolTests
{
    private const string Rule = "java:S2077";

    private static Harness Create(FakeSonar? sonar = null, ApprovalOutcome approval = ApprovalOutcome.Approved, ServerSettings? settings = null, TimeProvider? time = null,
        PermissionMode? status = null, PermissionMode? comments = null)
    {
        // Writing is Blocked by default; the tests switch it on for every project (Ask unless given).
        var h = new Harness(sonar, settings, new FakeManager(approval), time: time);
        h.Permissions.Update(s =>
        {
            s.Groups[ToolGroup.Status] = status ?? PermissionMode.Ask;
            s.Groups[ToolGroup.Comments] = comments ?? PermissionMode.Ask;
        });
        return h;
    }

    private static FakeManager Manager(Harness h) => (FakeManager)h.Manager;

    private static bool OnlyReads(FakeSonar s) => s.Writes.Count == 0;

    private static FakeSonar WithMany(int count, string version = "10.8.0.100206")
    {
        var s = FakeSonar.Sample(version);
        for (var n = 0; n < count; n++)
        {
            s.Add($"M{n:0000}", "SHOP", $"src/Gen{n / 50}.java", n % 50 + 1, Rule, (Category.Security, "HIGH"));
        }

        return s;
    }

    [Fact]
    public async Task Status_without_comment_fails_before_any_request()
    {
        using var h = Create(status: PermissionMode.Allowed);
        var error = await h.Error("sonar_set_status", new { findingKey = "AX1", action = "accept" });
        Assert.Equal("Parameter “comment” is missing.", error);
        Assert.Empty(h.Sonar.Queries);
        Assert.True(OnlyReads(h.Sonar));
    }

    [Fact]
    public async Task Two_selections_are_refused_before_any_request()
    {
        using var h = Create(status: PermissionMode.Allowed);
        var error = await h.Error("sonar_set_status", new { findingKey = "AX1", ruleKey = Rule, action = "accept", comment = "ok" });
        Assert.Equal("Give exactly one of findingKey, findingKeys or ruleKey.", error);
        Assert.Empty(h.Sonar.Queries);
    }

    [Fact]
    public async Task Bulk_dry_run_returns_preview_and_writes_nothing()
    {
        using var h = Create(WithMany(20));
        var (summary, body) = await h.Ok("sonar_set_status", new { ruleKey = Rule, projects = new[] { "SHOP" }, action = "accept", comment = "internal endpoint" });

        Assert.StartsWith("Preview p-", summary);
        Assert.Contains("· nothing changed. Would accept 23 findings in SHOP.", summary);
        Assert.Equal(23, (int)body["count"]!);
        Assert.Equal(23, (int)body["projects"]!["SHOP"]!);
        Assert.Equal(10, body["first"]!.AsArray().Count);
        Assert.Equal("AX1", (string)body["first"]![0]!["key"]!);
        Assert.Equal("accept", (string)body["transition"]!);
        Assert.Equal(2, (int)body["bySeverity"]!["BLOCKER"]!);
        Assert.Equal(21, (int)body["bySeverity"]!["HIGH"]!);
        Assert.Equal(0, (int)body["alreadyInTargetStatus"]!);
        Assert.True(OnlyReads(h.Sonar));
        Assert.Empty(Manager(h).Requests);
        Assert.NotNull(h.Executor.Previews.Peek((string)body["previewId"]!));
    }

    [Fact]
    public async Task Dry_run_shows_mode_and_asks_nothing()
    {
        using var h = Create();
        var (_, body) = await h.Ok("sonar_set_status", new { ruleKey = Rule, projects = new[] { "SHOP" }, action = "accept", comment = "ok" });
        Assert.Equal("Ask", (string)body["mode"]!);
        Assert.Empty(Manager(h).Requests);
        var record = h.Records().Last();
        Assert.Equal(WriteStep.DryRun, record.Step);
        Assert.Equal((string)body["previewId"]!, record.PreviewId);
    }

    [Fact]
    public async Task Single_finding_is_written_at_once_with_prefix()
    {
        using var h = Create(comments: PermissionMode.Allowed);
        var (summary, body) = await h.Ok("sonar_comment", new { findingKey = "AX1", text = "internal endpoint" });

        Assert.StartsWith("comment 1 finding in SHOP: 1 done, 0 skipped, 0 failed (job j-", summary);
        Assert.Equal(["AX1"], body["done"]!.AsArray().Select(n => (string)n!));
        var write = Assert.Single(h.Sonar.Writes);
        Assert.Equal("add_comment", write.Kind);
        Assert.Equal("[AI-assisted review] internal endpoint", write.Comment);
    }

    [Fact]
    public async Task Execute_writes_exactly_the_preview_after_approval()
    {
        using var h = Create(WithMany(2));
        var (_, preview) = await h.Ok("sonar_set_status", new { ruleKey = Rule, projects = new[] { "SHOP" }, action = "accept", comment = "internal endpoint" });
        var id = (string)preview["previewId"]!;
        h.Sonar.Add("LATE1", "SHOP", "src/Late.java", 1, Rule, (Category.Security, "HIGH"));

        var (summary, body) = await h.Ok("sonar_set_status", new { previewId = id });

        Assert.StartsWith("accept 5 findings in SHOP: 5 done, 0 skipped, 0 failed (job j-", summary);
        var bulk = Assert.Single(h.Sonar.Writes);
        Assert.Equal("bulk_change", bulk.Kind);
        Assert.DoesNotContain("LATE1", bulk.Keys);
        Assert.Equal("accept", bulk.Transition);
        Assert.Equal("[AI-assisted review] internal endpoint", bulk.Comment);

        var request = Assert.Single(Manager(h).Requests);
        Assert.Equal("Claude Code wants to accept 5 findings in SHOP", request.Title);
        Assert.Equal(5, request.FindingCount);
        Assert.Equal("accept 5", request.Write!.ButtonText);
        Assert.Equal(id, request.Write.PreviewId);
        Assert.Equal(0, request.Write.ChangedSince);
        Assert.Equal("[AI-assisted review] internal endpoint", request.Write.Comment);
        Assert.Equal(5, request.Write.First.Count);
        Assert.Equal((string)body["jobId"]!, h.Records().Last().JobId);
    }

    [Fact]
    public async Task Denied_approval_writes_nothing()
    {
        using var h = Create(approval: ApprovalOutcome.Denied);
        var (_, preview) = await h.Ok("sonar_set_status", new { ruleKey = Rule, projects = new[] { "SHOP" }, action = "accept", comment = "ok" });
        var error = await h.Error("sonar_set_status", new { previewId = (string)preview["previewId"]! });
        Assert.StartsWith("Denied by the user", error);
        Assert.True(OnlyReads(h.Sonar));
    }

    [Fact]
    public async Task Expired_preview_is_refused()
    {
        var time = new ManualTime(DateTimeOffset.UtcNow);
        using var h = Create(time: time, status: PermissionMode.Allowed);
        var (_, preview) = await h.Ok("sonar_set_status", new { ruleKey = Rule, projects = new[] { "SHOP" }, action = "accept", comment = "ok" });
        var id = (string)preview["previewId"]!;
        time.Now = time.Now.AddMinutes(16);

        var error = await h.Error("sonar_set_status", new { previewId = id });
        Assert.Equal($"Preview {id} unknown or expired – make a new dry run.", error);
        Assert.True(OnlyReads(h.Sonar));
    }

    [Fact]
    public async Task Preview_runs_only_once()
    {
        using var h = Create(status: PermissionMode.Allowed);
        var (_, preview) = await h.Ok("sonar_set_status", new { ruleKey = Rule, projects = new[] { "SHOP" }, action = "accept", comment = "ok" });
        var id = (string)preview["previewId"]!;
        await h.Ok("sonar_set_status", new { previewId = id });

        Assert.Equal($"Preview {id} unknown or expired – make a new dry run.", await h.Error("sonar_set_status", new { previewId = id }));
        Assert.Single(h.Sonar.Writes);
    }

    [Fact]
    public async Task Preview_with_selection_or_other_tool_is_refused()
    {
        using var h = Create(status: PermissionMode.Allowed, comments: PermissionMode.Allowed);
        var (_, preview) = await h.Ok("sonar_set_status", new { ruleKey = Rule, projects = new[] { "SHOP" }, action = "accept", comment = "ok" });
        var id = (string)preview["previewId"]!;

        Assert.Contains("With “previewId” give nothing else (got “action”)", await h.Error("sonar_set_status", new { previewId = id, action = "reopen" }));
        Assert.Equal($"Preview {id} was made by sonar_set_status – execute it with sonar_set_status.", await h.Error("sonar_comment", new { previewId = id }));
        await h.Ok("sonar_set_status", new { previewId = id });
    }

    [Fact]
    public async Task Limit_refuses_the_dry_run_without_preview()
    {
        using var h = Create(WithMany(20), settings: new ServerSettings { MaxWriteFindings = 10 });
        var error = await h.Error("sonar_set_status", new { ruleKey = Rule, projects = new[] { "SHOP" }, action = "accept", comment = "ok" });
        Assert.Equal("23 findings match – more than the limit of 10 per job. Narrow the filter (projects, severity, branch).", error);
        Assert.Null(h.Records().Last().PreviewId);
    }

    [Fact]
    public async Task Changed_findings_are_skipped()
    {
        using var h = Create(status: PermissionMode.Allowed);
        var (_, preview) = await h.Ok("sonar_set_status", new { ruleKey = Rule, projects = new[] { "SHOP" }, action = "accept", comment = "ok" });
        h.Sonar.Touch("AX2");

        var (summary, body) = await h.Ok("sonar_set_status", new { previewId = (string)preview["previewId"]! });

        Assert.StartsWith("accept 3 findings in SHOP: 2 done, 1 skipped, 0 failed (job j-", summary);
        Assert.Equal("AX2", (string)body["skipped"]![0]!["key"]!);
        Assert.Equal("changed since the dry run", (string)body["skipped"]![0]!["reason"]!);
        Assert.Equal(["AX1", "AX3"], Assert.Single(h.Sonar.Writes).Keys);
        var record = h.Records().Last();
        Assert.Equal((WriteStep.Execute, 2, 1, 0), (record.Step, record.Done, record.Skipped, record.Failed));
    }

    [Fact]
    public async Task Old_server_uses_wontfix()
    {
        using var h = Create(FakeSonar.Sample("9.9.4.87374", "developer"), status: PermissionMode.Allowed);
        await h.Ok("sonar_set_status", new { findingKey = "AX1", action = "accept", comment = "ok" });
        Assert.Contains(h.Sonar.Writes, w => w is { Kind: "do_transition", Transition: "wontfix" });
        Assert.Equal("WONTFIX", h.Sonar.Issues.Single(i => i.Key == "AX1").Resolution);
    }

    [Fact]
    public async Task Large_job_is_split_into_packages_of_500()
    {
        using var h = Create(WithMany(737), status: PermissionMode.Allowed);
        var (_, preview) = await h.Ok("sonar_set_status", new { ruleKey = Rule, projects = new[] { "SHOP" }, action = "false_positive", comment = "generated code" });
        Assert.Equal(740, (int)preview["count"]!);

        var (summary, _) = await h.Ok("sonar_set_status", new { previewId = (string)preview["previewId"]! });

        Assert.Equal([500, 240], h.Sonar.Writes.Select(w => w.Keys.Count));
        Assert.All(h.Sonar.Writes, w => Assert.Equal("falsepositive", w.Transition));
        Assert.Contains("740 done", summary);
    }

    [Fact]
    public async Task Job_file_holds_keys_and_results_but_no_comment()
    {
        using var h = Create(status: PermissionMode.Allowed);
        var (_, preview) = await h.Ok("sonar_set_status", new { ruleKey = Rule, projects = new[] { "SHOP" }, action = "accept", comment = "internal endpoint" });
        var (_, body) = await h.Ok("sonar_set_status", new { previewId = (string)preview["previewId"]! });
        var jobId = (string)body["jobId"]!;

        var text = File.ReadAllText(h.Executor.Jobs.FileFor(jobId));
        Assert.Contains("AX1", text);
        Assert.DoesNotContain("internal endpoint", text);
        var job = h.Executor.Jobs.Get(jobId)!;
        Assert.Equal(("accept", "Claude Code", 3), (job.Action, job.Client, job.Done));
        Assert.All(job.Findings, f => Assert.Equal("OPEN", f.StatusBefore));
        Assert.True(job.CanUndo);

        var log = string.Concat(Directory.GetFiles(h.Paths.LogsDirectory).Select(File.ReadAllText));
        Assert.DoesNotContain("internal endpoint", log);
    }

    [Fact]
    public async Task Writing_blocked_for_one_project_refuses_it()
    {
        using var h = Create(status: PermissionMode.Allowed);
        h.Permissions.Update(s => s.ForProject(PermissionSettings.ProjectKey(h.Instance.Id, "SHOP")).Groups[ToolGroup.Status] = PermissionMode.Blocked);
        var error = await h.Error("sonar_set_status", new { findingKey = "AX1", action = "accept", comment = "ok" });
        Assert.Equal("Blocked for SHOP.", error);
        Assert.True(OnlyReads(h.Sonar));
    }

    [Fact]
    public async Task Write_tools_are_blocked_by_default_and_offered_once_switched_on()
    {
        using var off = new Harness();
        Assert.DoesNotContain(off.Executor.VisibleTools(), t => t.Name == "sonar_comment");
        Assert.DoesNotContain(off.Executor.VisibleTools(), t => t.Name == "sonar_set_status");
        Assert.StartsWith("Tool blocked. Writing is off until the user sets Comments or Status to Allowed or Ask", await off.Error("sonar_comment", new { findingKey = "AX1", text = "x" }));

        // Switched on for one project only: offered, and refused for the others.
        using var one = new Harness();
        one.Permissions.Update(s => s.ForProject(PermissionSettings.ProjectKey(one.Instance.Id, "OPS")).Groups[ToolGroup.Status] = PermissionMode.Allowed);
        Assert.Contains(one.Executor.VisibleTools(), t => t.Name == "sonar_set_status");
        Assert.Equal("Blocked for SHOP (writing not switched on).", await one.Error("sonar_set_status", new { findingKey = "AX1", action = "accept", comment = "ok" }));
    }

    [Fact]
    public async Task Comment_allowed_but_status_blocked_without_administer_issues()
    {
        using var h = Create(status: PermissionMode.Allowed, comments: PermissionMode.Allowed);
        h.Store.Update(h.Instance.Id, i => i.ProjectRights["OPS"] = new ProjectRights("yes", "no", DateTimeOffset.UtcNow));

        await h.Ok("sonar_comment", new { findingKey = "BX1", text = "checked" });
        var error = await h.Error("sonar_set_status", new { findingKey = "BX1", action = "accept", comment = "ok" });
        Assert.Equal("Blocked for OPS (token may not change the status – Administer Issues missing).", error);
    }

    [Fact]
    public async Task Reopen_by_rule_takes_accepted_findings()
    {
        using var h = Create(status: PermissionMode.Allowed);
        await h.Ok("sonar_set_status", new { findingKeys = new[] { "AX1", "AX2" }, action = "accept", comment = "ok", dryRun = false });

        var (_, preview) = await h.Ok("sonar_set_status", new { ruleKey = Rule, projects = new[] { "SHOP" }, action = "reopen", comment = "wrong call" });
        Assert.Equal(2, (int)preview["count"]!);
        var (summary, _) = await h.Ok("sonar_set_status", new { previewId = (string)preview["previewId"]! });
        Assert.Contains("2 done", summary);
        Assert.All(h.Sonar.Issues.Where(i => i.Key is "AX1" or "AX2"), i => Assert.Equal("OPEN", i.Status));
    }

    [Fact]
    public async Task Findings_without_the_transition_are_skipped()
    {
        using var h = Create(status: PermissionMode.Allowed);
        await h.Ok("sonar_set_status", new { findingKey = "AX1", action = "accept", comment = "ok" });
        var (_, preview) = await h.Ok("sonar_set_status", new { findingKeys = new[] { "AX1", "AX2" }, action = "accept", comment = "ok" });
        Assert.Equal(1, (int)preview["alreadyInTargetStatus"]!);

        var (summary, body) = await h.Ok("sonar_set_status", new { previewId = (string)preview["previewId"]! });
        Assert.Contains("1 done, 1 skipped", summary);
        Assert.Equal("transition not allowed", (string)body["skipped"]![0]!["reason"]!);
    }

    [Fact]
    public async Task Refused_write_is_reported_as_failed()
    {
        var sonar = FakeSonar.Sample();
        sonar.RefuseWrites = true;
        using var h = Create(sonar, status: PermissionMode.Allowed);
        var (summary, body) = await h.Ok("sonar_set_status", new { findingKey = "AX1", action = "accept", comment = "ok" });
        Assert.Contains("0 done, 0 skipped, 1 failed", summary);
        Assert.Contains("Administer Issues", (string)body["failed"]![0]!["reason"]!);
    }
}

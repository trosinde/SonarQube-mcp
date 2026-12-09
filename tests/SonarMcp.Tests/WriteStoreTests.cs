using SonarMcp.Core.Sonar;
using SonarMcp.Core.Writes;

namespace SonarMcp.Tests;

public sealed class PreviewStoreTests
{
    private static WritePreview Preview(string id, DateTimeOffset now, int minutes = 15) => new()
    {
        Id = id,
        Tool = "sonar_set_status",
        Action = WriteAction.Accept,
        InstanceId = "i1",
        InstanceName = "PROD",
        CreatedAt = now,
        ExpiresAt = now.AddMinutes(minutes),
        Findings = [],
    };

    [Fact]
    public void Preview_expires_and_is_taken_once()
    {
        var time = new ManualTime(new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero));
        var store = new PreviewStore(time);
        store.Add(Preview("p-00000001", time.Now));
        store.Add(Preview("p-00000002", time.Now));

        Assert.NotNull(store.Take("p-00000001"));
        Assert.Null(store.Take("p-00000001"));

        time.Now = time.Now.AddMinutes(15);
        Assert.Null(store.Peek("p-00000002"));
        Assert.Null(store.Take("p-00000002"));
    }

    [Fact]
    public void Ids_look_like_p_and_eight_hex()
    {
        Assert.Matches("^p-[0-9a-f]{8}$", PreviewStore.NewId());
        Assert.Matches("^j-[0-9a-f]{8}$", JobStore.NewId());
    }
}

public sealed class JobStoreTests
{
    [Fact]
    public void Jobs_round_trip_mark_undone_and_expire_after_30_days()
    {
        using var dir = new TempDir();
        var time = new ManualTime(new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero));
        var store = new JobStore(dir.AppPaths, time);
        var job = new WriteJob
        {
            JobId = "j-0419aaaa",
            Time = time.Now,
            Client = "Claude Code",
            Tool = "sonar_set_status",
            Action = "accept",
            Findings = [new JobFinding("AX1", "SHOP", WriteResult.Done, null, "OPEN"), new JobFinding("AX2", "SHOP", WriteResult.Skipped, WriteReasons.Changed, "OPEN")],
        };
        store.Save(job);
        store.Save(job with { JobId = "j-old00000", Time = time.Now.AddDays(-31) });

        var loaded = store.Get("j-0419aaaa")!;
        Assert.Equal((1, 1, 0), (loaded.Done, loaded.Skipped, loaded.Failed));
        Assert.True(loaded.CanUndo);
        Assert.Equal(2, store.List().Count);

        store.MarkUndone("j-0419aaaa", "j-undo0000");
        Assert.False(store.Get("j-0419aaaa")!.CanUndo);
        Assert.Null(store.Get("../secrets"));

        Assert.Equal(1, store.Cleanup());
        Assert.Equal(["j-0419aaaa"], store.List().Select(j => j.JobId));
    }

    [Fact]
    public void Comment_jobs_have_no_undo()
    {
        var job = new WriteJob { JobId = "j-1", Action = "comment", Findings = [new JobFinding("AX1", "SHOP", WriteResult.Done)] };
        Assert.False(job.CanUndo);
    }
}

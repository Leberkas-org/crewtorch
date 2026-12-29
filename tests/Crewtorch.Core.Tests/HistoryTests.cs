using static Crewtorch.Core.Tests.Sample;

namespace Crewtorch.Core.Tests;

public class HistoryTests
{
    readonly Sample world = new();

    void Expire()
    {
        foreach (var id in RetentionRules.Expired(world.State, new RetentionSettings(), world.Now))
            world.State = WorldRules.Apply(world.State, new VersionRemoved(id, VersionRemoval.Expired));
    }

    VersionId PlayRun()
    {
        world.Now += TimeSpan.FromHours(1);
        world.Host(Anna);
        var version = world.Play(Anna);
        world.Back(Anna);
        return version;
    }

    [Fact]
    public void Autosaves_of_one_run_leave_one_version()
    {
        var first = world.State.Head;
        var run = RunId.New();
        world.Host(Anna);
        VersionId last = default;
        for (var i = 0; i < 12; i++) last = world.Play(Anna, run);
        Assert.Equal([first, last], world.State.Versions.Select(v => v.Id));
        Assert.Equal(first, world.State.Find(last)!.ParentId);
    }

    [Fact]
    public void Every_run_of_a_session_is_kept()
    {
        world.Host(Anna);
        for (var i = 0; i < 3; i++) world.Play(Anna);
        Assert.Equal(4, world.State.Versions.Count);
    }

    [Fact]
    public void Pinned_autosave_is_not_replaced()
    {
        var run = RunId.New();
        world.Host(Anna);
        var pinned = world.Play(Anna, run);
        world.Do(new SetPinned(RequestId.New(), Ben, pinned, true));
        world.Play(Anna, run);
        Assert.NotNull(world.State.Find(pinned));
    }

    [Fact]
    public void Eleventh_run_removes_the_oldest()
    {
        var oldest = world.State.Head;
        for (var i = 0; i < 9; i++) PlayRun();
        Expire();
        Assert.NotNull(world.State.Find(oldest));
        PlayRun();
        Expire();
        Assert.Null(world.State.Find(oldest));
        Assert.Equal(10, world.State.Versions.Count);
    }

    [Fact]
    public void Pinned_versions_survive_until_unpinned()
    {
        var oldest = world.State.Head;
        world.Do(new SetPinned(RequestId.New(), Anna, oldest, true));
        for (var i = 0; i < 15; i++) PlayRun();
        Expire();
        Assert.NotNull(world.State.Find(oldest));
        world.Do(new SetPinned(RequestId.New(), Ben, oldest, false));
        Expire();
        Assert.Null(world.State.Find(oldest));
    }

    [Fact]
    public void Side_copies_expire_after_30_days()
    {
        var copy = world.SideCopy(Anna, world.State.Head);
        world.Now += TimeSpan.FromDays(30);
        Expire();
        Assert.NotNull(world.State.Find(copy));
        world.Now += TimeSpan.FromMinutes(1);
        Expire();
        Assert.Null(world.State.Find(copy));
    }

    [Fact]
    public void Old_head_that_becomes_a_side_copy_gets_the_full_time()
    {
        var old = world.State.Head;
        world.Now += TimeSpan.FromDays(200);
        var copy = world.SideCopy(Ben, old);
        world.Do(new PushSideCopy(RequestId.New(), Ben, copy, old));
        Expire();
        Assert.NotNull(world.State.Find(old));
    }

    [Fact]
    public void Head_never_expires()
    {
        world.Now += TimeSpan.FromDays(5000);
        Assert.Empty(RetentionRules.Expired(world.State, new RetentionSettings(0, 0), world.Now));
    }

    [Fact]
    public void Restore_copies_an_old_version()
    {
        var old = world.State.Head;
        var head = PlayRun();
        var restored = VersionId.New();
        world.Do(new Restore(RequestId.New(), Ben, old, world.State.Head, restored));
        Assert.Equal(restored, world.State.Head);
        Assert.Equal(world.State.Find(old)!.Files, world.State.Find(restored)!.Files);
        Assert.Equal((head, Ben, VersionKind.Restored),
            (world.State.Find(restored)!.ParentId, world.State.Find(restored)!.Author, world.State.Find(restored)!.Kind));
        Assert.NotNull(world.State.Find(head));
    }

    [Fact]
    public void Restore_is_refused_when_hosted_unknown_or_already_head()
    {
        var old = world.State.Head;
        world.Refused(new Restore(RequestId.New(), Ben, old, world.State.Head, VersionId.New()), RefusalCode.IsHead);
        world.Refused(new Restore(RequestId.New(), Ben, VersionId.New(), world.State.Head, VersionId.New()), RefusalCode.VersionNotFound);
        PlayRun();
        world.Host(Anna);
        Assert.Equal(Anna, world.Refused(new Restore(RequestId.New(), Ben, old, world.State.Head, VersionId.New()), RefusalCode.AlreadyHosted).Host);
    }

    [Fact]
    public void Only_admins_delete_and_never_the_head()
    {
        var old = world.State.Head;
        var head = PlayRun();
        world.Refused(new DeleteVersion(RequestId.New(), Ben, old, false), RefusalCode.NotAdmin);
        world.Refused(new DeleteVersion(RequestId.New(), Ben, head, true), RefusalCode.IsHead);
        world.Refused(new DeleteVersion(RequestId.New(), Ben, VersionId.New(), true), RefusalCode.VersionNotFound);
        world.Do(new DeleteVersion(RequestId.New(), Ben, old, true));
        Assert.Null(world.State.Find(old));
    }

    [Fact]
    public void Unknown_version_cannot_be_pinned() =>
        world.Refused(new SetPinned(RequestId.New(), Ben, VersionId.New(), true), RefusalCode.VersionNotFound);

    [Fact]
    public void Restore_is_refused_when_the_head_changed_meanwhile()
    {
        var old = world.State.Head;
        var seen = PlayRun();
        var head = PlayRun();
        var refusal = world.Refused(new Restore(RequestId.New(), Ben, old, seen, VersionId.New()), RefusalCode.HeadMoved);
        Assert.Equal(head, refusal.Head);
    }
}

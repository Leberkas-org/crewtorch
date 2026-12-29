using static Crewtorch.Core.Tests.Sample;

namespace Crewtorch.Core.Tests;

public class MismatchTests
{
    readonly Sample world = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Unsent_progress_after_a_takeover_is_a_mismatch(bool headMoved)
    {
        var session = world.Host(Anna);
        var basedOn = world.State.Head;
        world.TakenOver(Ben);
        if (headMoved) world.Play(Ben);
        Assert.Equal(CopyStatus.Mismatch, MismatchRules.Check(new LocalCopy(basedOn, true, session), world.State));
        Assert.Equal(CopyStatus.NothingToSend, MismatchRules.Check(new LocalCopy(basedOn, false, session), world.State));
    }

    [Fact]
    public void Holder_can_upload()
    {
        var session = world.Host(Anna);
        Assert.Equal(CopyStatus.CanUpload, MismatchRules.Check(new LocalCopy(world.State.Head, true, session), world.State));
        Assert.Equal(CopyStatus.Mismatch, MismatchRules.Check(new LocalCopy(VersionId.New(), true, session), world.State));
    }

    [Fact]
    public void Free_world_is_still_a_mismatch() =>
        Assert.Equal(CopyStatus.Mismatch, MismatchRules.Check(new LocalCopy(world.State.Head, true, null), world.State));

    [Fact]
    public void Side_copy_leaves_the_head_alone()
    {
        world.Host(Ben);
        var head = world.State.Head;
        var copy = world.SideCopy(Anna, head);
        Assert.Equal(head, world.State.Head);
        Assert.Equal(VersionKind.SideCopy, world.State.Find(copy)!.Kind);
        Assert.Equal(Ben, world.State.Session!.Host);
    }

    [Fact]
    public void Push_swaps_the_two_versions()
    {
        var head = world.State.Head;
        var copy = world.SideCopy(Anna, head);
        world.Do(new PushSideCopy(RequestId.New(), Anna, copy, head));
        Assert.Equal(copy, world.State.Head);
        Assert.Equal(VersionKind.Run, world.State.Find(copy)!.Kind);
        Assert.Equal(VersionKind.SideCopy, world.State.Find(head)!.Kind);
    }

    [Fact]
    public void Push_waits_for_the_current_host()
    {
        var head = world.State.Head;
        var copy = world.SideCopy(Anna, head);
        world.Host(Ben);
        Assert.Equal(Ben, world.Refused(new PushSideCopy(RequestId.New(), Anna, copy, head), RefusalCode.AlreadyHosted).Host);
        world.Back(Ben);
        world.Do(new PushSideCopy(RequestId.New(), Anna, copy, head));
    }

    [Fact]
    public void Push_is_refused_when_the_head_changed_meanwhile()
    {
        var seen = world.State.Head;
        var copy = world.SideCopy(Anna, seen);
        world.Host(Ben);
        var head = world.Play(Ben);
        world.Back(Ben);
        Assert.Equal(head, world.Refused(new PushSideCopy(RequestId.New(), Anna, copy, seen), RefusalCode.HeadMoved).Head);
    }

    [Fact]
    public void Only_side_copies_can_be_pushed()
    {
        var old = world.State.Head;
        world.Host(Anna);
        var head = world.Play(Anna);
        world.Back(Anna);
        world.Refused(new PushSideCopy(RequestId.New(), Anna, old, head), RefusalCode.NotASideCopy);
        world.Refused(new PushSideCopy(RequestId.New(), Anna, VersionId.New(), head), RefusalCode.VersionNotFound);
    }

    [Fact]
    public void Autosaves_after_losing_the_session_leave_one_side_copy()
    {
        var run = RunId.New();
        var first = Version(world.State.Head, run);
        var second = Version(first.Id, run);
        world.Do(new CommitSideCopy(RequestId.New(), Anna, first));
        world.Do(new CommitSideCopy(RequestId.New(), Anna, second));
        Assert.Null(world.State.Find(first.Id));
        Assert.Equal(world.State.Head, world.State.Find(second.Id)!.ParentId);
    }

    [Fact]
    public void Side_copies_of_different_runs_are_both_kept()
    {
        var first = world.SideCopy(Anna, world.State.Head);
        var second = world.SideCopy(Anna, first);
        Assert.NotNull(world.State.Find(first));
        Assert.NotNull(world.State.Find(second));
    }

    [Fact]
    public void Former_head_is_kept_when_its_author_plays_on()
    {
        var run = RunId.New();
        world.Host(Anna);
        var former = world.Play(Anna, run);
        world.Do(new EndSession(RequestId.New(), Ben, world.State.Session!.Id, true));
        var copy = world.SideCopy(Ben, former);
        world.Now += TimeSpan.FromMinutes(1);
        world.Do(new PushSideCopy(RequestId.New(), Ben, copy, former));
        world.Do(new CommitSideCopy(RequestId.New(), Anna, Version(former, run)));
        Assert.NotNull(world.State.Find(former));
    }
}

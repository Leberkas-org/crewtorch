using static Crewtorch.Core.Tests.Sample;

namespace Crewtorch.Core.Tests;

public class HostingTests
{
    readonly Sample world = new();

    [Fact]
    public void Ids_compare_by_value_and_reject_empty_values()
    {
        var value = Guid.NewGuid();
        Assert.Equal(new WorldId(value), new WorldId(value));
        Assert.Throws<ArgumentException>(() => new VersionId(Guid.Empty));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SteamId(5));
    }

    [Fact]
    public void Free_world_can_be_hosted()
    {
        var session = SessionId.New();
        var answer = world.Do(new TakeHosting(RequestId.New(), Anna, session));
        Assert.Equal(new Outcome(world.State.Head, session), answer.Outcome);
        Assert.Equal(new HostingSession(session, Anna, world.Now), world.State.Session);
    }

    [Fact]
    public void Hosted_world_names_its_host()
    {
        world.Host(Anna);
        Assert.Equal(Anna, world.Refused(new TakeHosting(RequestId.New(), Ben, SessionId.New()), RefusalCode.AlreadyHosted).Host);
    }

    [Fact]
    public void Session_never_expires()
    {
        world.Host(Anna);
        world.Now += TimeSpan.FromDays(700);
        world.Refused(new TakeHosting(RequestId.New(), Ben, SessionId.New()), RefusalCode.AlreadyHosted);
        world.Play(Anna);
    }

    [Fact]
    public void Holder_moves_the_head()
    {
        world.Host(Anna);
        var before = world.State.Head;
        var version = world.Play(Anna);
        Assert.Equal(version, world.State.Head);
        Assert.Equal(before, world.State.Find(version)!.ParentId);
    }

    [Fact]
    public void Former_holder_cannot_move_the_head()
    {
        var old = world.Host(Anna);
        world.TakenOver(Ben);
        world.Refused(new CommitRun(RequestId.New(), Anna, old, Version(world.State.Head)), RefusalCode.NotHosting);
    }

    [Fact]
    public void Commit_must_continue_the_head()
    {
        var first = world.State.Head;
        var session = world.Host(Anna);
        world.Play(Anna);
        world.Refused(new CommitRun(RequestId.New(), Anna, session, Version(first)), RefusalCode.HeadMoved);
    }

    [Fact]
    public void Somebody_else_cannot_use_the_session()
    {
        var session = world.Host(Anna);
        world.Refused(new CommitRun(RequestId.New(), Ben, session, Version(world.State.Head)), RefusalCode.NotHosting);
        world.Refused(new HandBack(RequestId.New(), Ben, session, world.State.Head), RefusalCode.NotHosting);
    }

    [Theory]
    [InlineData(HostActivity.Offline)]
    [InlineData(HostActivity.Idle)]
    public void Member_takes_over(HostActivity activity)
    {
        var old = world.Host(Anna);
        var last = world.Play(Anna);
        var session = SessionId.New();
        world.Do(new TakeOver(RequestId.New(), Ben, old, session, activity, false));
        Assert.Equal((session, Ben, last), (world.State.Session!.Id, world.State.Session.Host, world.State.Head));
    }

    [Theory]
    [InlineData(HostActivity.Preparing, RefusalCode.HostBusy)]
    [InlineData(HostActivity.Playing, RefusalCode.HostBusy)]
    [InlineData(HostActivity.Uploading, RefusalCode.HostBusy)]
    [InlineData(HostActivity.Unknown, RefusalCode.HostUnknown)]
    public void Busy_host_can_only_be_replaced_by_an_admin(HostActivity activity, RefusalCode code)
    {
        var old = world.Host(Anna);
        var refusal = world.Refused(new TakeOver(RequestId.New(), Ben, old, SessionId.New(), activity, false), code);
        Assert.Equal((Anna, activity), (refusal.Host, refusal.Activity));
        world.Do(new TakeOver(RequestId.New(), Ben, old, SessionId.New(), activity, true));
    }

    [Fact]
    public void Takeover_applies_only_to_the_session_that_was_confirmed()
    {
        var old = world.Host(Anna);
        world.TakenOver(Ben);
        world.Refused(new TakeOver(RequestId.New(), Cleo, old, SessionId.New(), HostActivity.Offline, false), RefusalCode.SessionChanged);
        world.Back(Ben);
        world.Refused(new TakeOver(RequestId.New(), Cleo, old, SessionId.New(), HostActivity.Offline, false), RefusalCode.SessionChanged);
    }

    [Fact]
    public void Only_admins_end_a_session()
    {
        var session = world.Host(Anna);
        var last = world.Play(Anna);
        world.Refused(new EndSession(RequestId.New(), Ben, session, false), RefusalCode.NotAdmin);
        world.Do(new EndSession(RequestId.New(), Ben, session, true));
        Assert.Null(world.State.Session);
        Assert.Equal(last, world.State.Head);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Handing_back_frees_the_world(bool played)
    {
        world.Host(Anna);
        if (played) world.Play(Anna);
        var head = world.State.Head;
        world.Back(Anna);
        Assert.Null(world.State.Session);
        Assert.Equal(head, world.State.Head);
    }

    [Fact]
    public void Handing_back_needs_the_last_save()
    {
        var session = world.Host(Anna);
        world.Refused(new HandBack(RequestId.New(), Anna, session, VersionId.New()), RefusalCode.LastVersionMissing);
        Assert.NotNull(world.State.Session);
    }

    [Fact]
    public void Repeated_request_gets_the_same_answer_once()
    {
        var session = world.Host(Anna);
        var commit = new CommitRun(RequestId.New(), Anna, session, Version(world.State.Head));
        var first = world.Do(commit);
        var second = world.Do(commit);
        Assert.Equal(first.Outcome, second.Outcome);
        Assert.Empty(second.Changes);
        Assert.Single(world.State.Versions, v => v.Id == commit.Version.Id);
    }

    [Fact]
    public void Repeated_hand_back_is_answered_after_somebody_else_hosts()
    {
        var session = world.Host(Anna);
        var back = new HandBack(RequestId.New(), Anna, session, world.State.Head);
        var first = world.Do(back);
        world.Host(Ben);
        Assert.Equal(first.Outcome, world.Do(back).Outcome);
        Assert.Equal(Ben, world.State.Session!.Host);
    }

    [Fact]
    public void Request_id_of_somebody_else_is_refused()
    {
        var id = RequestId.New();
        world.Do(new TakeHosting(id, Anna, SessionId.New()));
        world.Refused(new TakeHosting(id, Ben, SessionId.New()), RefusalCode.RequestIdReused);
    }

    [Fact]
    public void Only_recent_requests_are_remembered()
    {
        for (var i = 0; i < 80; i++) { world.Host(Anna); world.Back(Anna); }
        Assert.Equal(WorldRules.RememberedRequests, world.State.Handled.Count);
    }

    [Fact]
    public void All_requests_of_the_current_session_are_remembered()
    {
        var take = new TakeHosting(RequestId.New(), Anna, SessionId.New());
        world.Do(take);
        var run = RunId.New();
        for (var i = 0; i < 80; i++) world.Play(Anna, run);
        Assert.Empty(world.Do(take).Changes);
    }

    [Fact]
    public void Version_id_cannot_be_used_twice()
    {
        var session = world.Host(Anna);
        var version = Version(world.State.Head);
        world.Do(new CommitRun(RequestId.New(), Anna, session, version));
        world.Refused(new CommitSideCopy(RequestId.New(), Ben, version), RefusalCode.VersionExists);
    }

    [Fact]
    public void Request_id_used_for_another_save_is_refused()
    {
        var session = world.Host(Anna);
        var id = RequestId.New();
        world.Do(new CommitRun(id, Anna, session, Version(world.State.Head)));
        world.Refused(new CommitRun(id, Anna, session, Version(world.State.Head)), RefusalCode.RequestIdReused);
    }
}

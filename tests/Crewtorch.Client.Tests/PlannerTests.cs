using Crewtorch.Client.Files;
using Crewtorch.Client.Worlds;
using Crewtorch.Core;
using Crewtorch.Games;
using Crewtorch.Protocol;

namespace Crewtorch.Client.Tests;

public class PlannerTests
{
    static readonly Guid Mine = Guid.NewGuid(), Theirs = Guid.NewGuid(), Head = Guid.NewGuid(), Older = Guid.NewGuid();
    static readonly SaveInfo Info = new("valley", "Valley", "07", 5);
    static readonly Stamp Stamp = new(1, DateTimeOffset.UnixEpoch);
    static readonly Placed Placed = new("valley.save", "h", Stamp, Info);
    static readonly Outgoing Waiting = new(Guid.NewGuid(), Guid.NewGuid(), "a", "h", Info, "1", DateTimeOffset.UnixEpoch);

    static World World(Guid? session, Guid? head = null)
    {
        var player = new Player("76561198000000001");
        return new(Guid.NewGuid(), Guid.NewGuid(), "W", "dirt-town",
            new(head ?? Head, player, DateTimeOffset.UnixEpoch, "1", [], VersionKind.Run, false), player, DateTimeOffset.UnixEpoch,
            session is { } s ? new(s, player, DateTimeOffset.UnixEpoch, HostActivity.Idle) : null);
    }

    static Situation Now(Notes notes, World? world) => new(notes, world, true, false, false, true, false, "100", DateTimeOffset.UnixEpoch);
    static readonly Notes Empty = new(Guid.NewGuid(), Guid.NewGuid(), "dirt-town");
    static readonly Notes Hosting = Empty with { SessionId = Mine, BasedOn = Head, Placed = Placed };

    [Fact]
    public void Nothing_happens_without_a_wish()
    {
        Assert.IsType<NextStep.Wait>(Planner.Next(Now(Empty, World(null))));
        Assert.IsType<NextStep.Wait>(Planner.Next(Now(Hosting, World(Mine))));
    }

    [Fact]
    public void Files_are_never_touched_while_the_game_runs()
    {
        Notes[] all = [
            Hosting with { Step = FileStep.MovingOut }, Hosting with { Placed = null, Step = FileStep.Placing },
            Hosting with { Placed = null, Wanted = Head, Incoming = new(Head, "h", Info, "1") }, Hosting with { SessionId = null }, Hosting with { HandBack = true }];
        foreach (var notes in all)
        {
            Assert.IsNotType<NextStep.Wait>(Planner.Next(Now(notes, World(Mine))));
            Assert.IsType<NextStep.Wait>(Planner.Next(Now(notes, World(Mine)) with { GameRuns = true }));
        }
    }

    [Fact]
    public void World_is_handed_back_only_when_everything_is_stored()
    {
        var notes = Hosting with { HandBack = true };
        Assert.Equal(new NextStep.AskToHandBack(Mine, Head), Planner.Next(Now(notes, World(Mine))));
        Assert.IsType<NextStep.Wait>(Planner.Next(Now(notes, World(Mine)) with { IsSettled = false }));
        Assert.IsType<NextStep.Wait>(Planner.Next(Now(notes, World(Mine)) with { IsOnline = false }));
        Assert.IsType<NextStep.Wait>(Planner.Next(Now(notes with { Doubt = new("?", null) }, World(Mine))));
        Assert.IsType<NextStep.PrepareCommit>(Planner.Next(Now(notes with { Queue = [Waiting] }, World(Mine))));
    }

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, true)]
    public void Only_the_host_on_top_of_the_head_continues_the_world(bool isHost, bool sameHead, bool asSideCopy) =>
        Assert.Equal(new NextStep.PrepareCommit(Waiting, asSideCopy),
            Planner.Next(Now(Hosting with { Queue = [Waiting] }, World(isHost ? Mine : Theirs, sameHead ? Head : Older))));

    [Fact]
    public void Commit_whose_answer_was_lost_is_repeated_unchanged()
    {
        var sent = Waiting with { RequestId = Guid.NewGuid(), BasedOn = Older };
        Assert.Equal(new NextStep.Upload(sent), Planner.Next(Now(Hosting with { Queue = [sent, Waiting] }, World(Theirs))));
    }

    [Fact]
    public void Open_decision_keeps_everything_in_place()
    {
        var notes = Hosting with { SessionId = null };
        Assert.IsType<NextStep.MoveOut>(Planner.Next(Now(notes, World(Theirs))));
        Assert.IsType<NextStep.Wait>(Planner.Next(Now(notes with { Choice = new(Older, Head) }, World(Theirs))));
        Assert.IsType<NextStep.Wait>(Planner.Next(Now(notes with { Doubt = new("?", Stamp) }, World(Theirs))));
        Assert.IsType<NextStep.Wait>(Planner.Next(Now(notes, World(Theirs)) with { IsSettled = false }));
    }

    [Fact]
    public void Old_click_on_host_is_forgotten_but_not_when_it_worked()
    {
        var notes = Empty with { Pending = new Request.Take(Guid.NewGuid(), Mine, DateTimeOffset.UnixEpoch) };
        var late = DateTimeOffset.UnixEpoch.AddMinutes(10);
        Assert.IsType<NextStep.SendRequest>(Planner.Next(Now(notes, World(null))));
        Assert.IsType<NextStep.GiveUpRequest>(Planner.Next(Now(notes, World(null)) with { Now = late }));
        Assert.IsType<NextStep.SendRequest>(Planner.Next(Now(notes, World(Mine)) with { Now = late }));
        Assert.IsType<NextStep.Wait>(Planner.Next(Now(notes, World(null)) with { Now = late, IsOnline = false }));
    }

    [Fact]
    public void Placing_goes_on_during_the_game_once_the_file_is_visible()
    {
        var notes = Hosting with { Placed = null, Step = FileStep.Placing };
        Assert.IsType<NextStep.Place>(Planner.Next(Now(notes, World(Mine)) with { GameRuns = true, SlotIsUsed = true }));
        Assert.IsType<NextStep.UndoPlacing>(Planner.Next(Now(notes with { HandBack = true }, World(Mine))));
    }

    [Fact]
    public void Hosting_waits_until_the_last_save_is_known_to_be_safe()
    {
        var now = Now(Empty with { Pending = new Request.Take(Guid.NewGuid(), Mine, DateTimeOffset.UnixEpoch) }, World(null));
        Assert.IsType<NextStep.Wait>(Planner.Next(now with { Library = LibraryCheck.Unknown }));
        Assert.IsType<NextStep.GiveUpRequest>(Planner.Next(now with { Library = LibraryCheck.Lost }));
    }

    [Fact]
    public void Lost_access_moves_the_copy_out_and_keeps_unsent_saves()
    {
        Assert.IsType<NextStep.AcceptTakeover>(Planner.Next(Now(Hosting, null) with { IsOnline = false, IsRemoved = true }));
        Assert.IsType<NextStep.Wait>(Planner.Next(Now(Hosting with { Queue = [Waiting] }, null) with { IsOnline = false, IsRemoved = true }));
    }
}

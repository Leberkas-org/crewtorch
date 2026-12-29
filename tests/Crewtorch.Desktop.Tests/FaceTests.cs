using Crewtorch.Client;
using Crewtorch.Client.Worlds;
using Crewtorch.Core;
using Crewtorch.Desktop.Models;
using Crewtorch.Games;
using Crewtorch.Protocol;

namespace Crewtorch.Desktop.Tests;

/// <summary>Every state of a save, with what the player sees and can do.</summary>
public sealed class FaceTests
{
    static readonly DateTimeOffset Now = new(2027, 1, 2, 20, 0, 0, TimeSpan.Zero);
    static readonly SteamId Me = new(TestServerIds.Anna);
    static readonly Player Anna = new(Me.Value.ToString(), "Anna"), Ben = new("76561198000000002", "Ben");
    static readonly Guid Id = Guid.NewGuid(), Crew = Guid.NewGuid();

    static class TestServerIds { public const ulong Anna = 76561198000000001; }

    internal static World World(Hosting? hosting = null, Player? author = null, int savedMinutesAgo = 120) =>
        new(Id, Crew, "Our valley", "dirt-town", new(Guid.NewGuid(), author ?? Ben, Now.AddMinutes(-savedMinutesAgo), "100", [], VersionKind.Run, false), author ?? Ben, Now.AddMinutes(-savedMinutesAgo), hosting);

    static Hosting By(Player host, HostActivity activity, int? players = null, int? savedMinutesAgo = null) =>
        new(Guid.NewGuid(), host, Now.AddHours(-1), activity, players, savedMinutesAgo is { } m ? Now.AddMinutes(-m) : null, Now.AddMinutes(-25));

    static Face Of(WorldStatus status, bool isAdmin = false, bool isOnline = true, bool knowsGame = true, bool hasPlayed = false) =>
        Face.Of(status, Me, isAdmin, isOnline, knowsGame, hasPlayed, Texts.English, Now);

    static WorldStatus Idle(World? world = null) => new(Id, Crew, world ?? World(), Phase.Idle, false);
    static WorldStatus Mine(Phase phase, Sentence? message = null, double? progress = null, bool unsent = false, int? players = null) =>
        new(Id, Crew, World(By(Anna, HostActivity.Playing)), phase, true, message, new("Load it."), progress, HasUnsentSave: unsent, Live: new(true, players, null));

    public static TheoryData<string, string, Act, bool, Act> States => new()
    {
        { "free", "Nobody is hosting", Act.Host, true, Act.None },
        { "free, offline", "Nobody is hosting", Act.Host, false, Act.None },
        { "unknown game", "This version of Crewtorch does not know the game yet", Act.Update, true, Act.None },
        { "Ben plays", "Ben is playing, 3 players", Act.StartGame, true, Act.None },
        { "Ben plays alone", "Ben is playing", Act.StartGame, true, Act.None },
        { "Ben plays, I am admin", "Ben is playing, 3 players", Act.StartGame, true, Act.TakeOver },
        { "Ben prepares", "Ben is about to play", Act.None, true, Act.None },
        { "Ben uploads", "Ben is uploading", Act.None, true, Act.None },
        { "Ben unknown", "Ben is hosting", Act.None, true, Act.None },
        { "Ben idle", "Ben is hosting but not playing", Act.TakeOver, true, Act.None },
        { "Ben gone", "Ben is hosting but offline", Act.TakeOver, true, Act.None },
        { "Ben gone, offline", "Ben is hosting but offline", Act.TakeOver, false, Act.None },
        { "my other PC is gone", "You are hosting on another PC", Act.TakeOver, true, Act.None },
        { "my other PC plays", "You are hosting on another PC", Act.TakeOver, false, Act.None },
        { "taking", "Getting the save for you", Act.Host, false, Act.None },
        { "downloading", "Downloading", Act.Cancel, true, Act.None },
        { "placing", "Placing the save in the game", Act.Cancel, true, Act.None },
        { "ready", "Ready to play", Act.StartGame, true, Act.StopHosting },
        { "playing", "You are playing, 2 players", Act.StopHosting, false, Act.None },
        { "playing alone", "You are playing", Act.StopHosting, false, Act.None },
        { "waiting", "You are still hosting", Act.StopHosting, true, Act.StartGame },
        { "uploading", "Uploading your last save", Act.StopHosting, false, Act.None },
        { "uploading, offline", "Your save is safe on this PC", Act.StopHosting, false, Act.None },
        { "not mine any more, uploading", "Uploading your last save", Act.StopHosting, false, Act.None },
        { "stopping", "Hosting is ending", Act.KeepHosting, true, Act.None },
        { "moving out", "Tidying up the game folder", Act.Host, false, Act.None },
        { "upload fails", "The upload does not work", Act.StopHosting, false, Act.None },
        { "download fails", "This does not work right now", Act.StopHosting, true, Act.None },
        { "damaged notes", "This does not work right now", Act.Host, true, Act.None },
        { "two versions", "There are two versions", Act.Decide, true, Act.None },
        { "another save", "Your decision is needed", Act.Decide, true, Act.None },
        { "first moment", "Checking", Act.None, true, Act.None },
        { "started offline", "Waiting for the server", Act.Host, false, Act.None },
    };

    static Face Named(string state) => state switch
    {
        "free" => Of(Idle()),
        "free, offline" => Of(Idle(), isOnline: false),
        "unknown game" => Of(Idle(), knowsGame: false),
        "Ben plays" => Of(Idle(World(By(Ben, HostActivity.Playing, 3, 4)))),
        "Ben plays alone" => Of(Idle(World(By(Ben, HostActivity.Playing, 1)))),
        "Ben plays, I am admin" => Of(Idle(World(By(Ben, HostActivity.Playing, 3))), isAdmin: true),
        "Ben prepares" => Of(Idle(World(By(Ben, HostActivity.Preparing)))),
        "Ben uploads" => Of(Idle(World(By(Ben, HostActivity.Uploading)))),
        "Ben unknown" => Of(Idle(World(By(Ben, HostActivity.Unknown)))),
        "Ben idle" => Of(Idle(World(By(Ben, HostActivity.Idle)))),
        "Ben gone" => Of(Idle(World(By(Ben, HostActivity.Offline)))),
        "Ben gone, offline" => Of(Idle(World(By(Ben, HostActivity.Offline))), isOnline: false),
        "my other PC is gone" => Of(Idle(World(By(Anna, HostActivity.Offline)))),
        "my other PC plays" => Of(Idle(World(By(Anna, HostActivity.Playing)))),
        "taking" => Of(Mine(Phase.Taking) with { IsMine = false }),
        "downloading" => Of(Mine(Phase.Downloading, progress: 0.6)),
        "placing" => Of(Mine(Phase.Placing)),
        "ready" => Of(Mine(Phase.Ready)),
        "playing" => Of(Mine(Phase.Playing, players: 2)),
        "playing alone" => Of(Mine(Phase.Playing, players: 1)),
        "waiting" => Of(Mine(Phase.Ready), hasPlayed: true),
        "uploading" => Of(Mine(Phase.Uploading, progress: 0.5, unsent: true)),
        "uploading, offline" => Of(Mine(Phase.Uploading, unsent: true), isOnline: false),
        "not mine any more, uploading" => Of(Mine(Phase.Uploading, unsent: true) with { IsMine = false }),
        "stopping" => Of(Mine(Phase.HandingBack)),
        "moving out" => Of(Mine(Phase.MovingOut) with { IsMine = false }),
        "upload fails" => Of(Mine(Phase.Problem, new("Full."), unsent: true)),
        "download fails" => Of(Mine(Phase.Problem, new("Full."))),
        "damaged notes" => Of(Idle() with { Phase = Phase.Problem, Message = new("Damaged.") }),
        "two versions" => Of(Idle() with { Phase = Phase.NeedsDecision, Question = Question.PushOrPull }),
        "another save" => Of(Mine(Phase.NeedsDecision) with { Question = Question.IsItTheSharedWorld }),
        "started offline" => Of(Idle() with { World = null }, isOnline: false),
        "first moment" => Of(Idle() with { World = null }),
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };

    [Theory]
    [MemberData(nameof(States))]
    public void Every_state_says_what_is_going_on_and_offers_one_action(string state, string title, Act main, bool isPossible, Act second)
    {
        var face = Named(state);
        Assert.Equal((title, main, isPossible, second), (face.Title, face.Main, face.IsPossible, face.Second));
    }

    [Fact]
    public void Problems_and_reasons_are_told()
    {
        Assert.Equal("Full.", Named("upload fails").Text);
        Assert.Equal("Damaged.", Named("damaged notes").Text);
        Assert.Equal("Load it.", Named("ready").Text);
        Assert.Equal("Offline, trying again", Named("free, offline").Why);
        Assert.Equal("Last save 4 minutes ago. Join Ben in the game.", Named("Ben plays").Text);
        Assert.Contains("25 minutes ago", Named("Ben gone").Text);
        Assert.Equal(0.6, Named("downloading").Progress);
    }

    [Fact]
    public void Every_phase_has_a_title_in_both_languages()
    {
        foreach (var phase in Enum.GetValues<Phase>())
            foreach (var isMine in new[] { true, false })
                foreach (var texts in new[] { Texts.English, Texts.German })
                    Assert.NotEqual("", Face.Of(Mine(phase) with { IsMine = isMine }, Me, false, true, true, false, texts, Now).Title);
    }
}

public sealed class NotifierTests
{
    readonly Notifier notifier = new();
    readonly WorldStatus quiet;

    public NotifierTests() => quiet = new(Guid.NewGuid(), Guid.NewGuid(), FaceTests.World(), Phase.Idle, false);

    static ClientState State(WorldStatus status) => new(true, null, [], ClientState.Start.Worlds.Add(status.WorldId, status), true);
    List<string> Told(WorldStatus before, WorldStatus after, Settings? settings = null) =>
        [.. notifier.Compare(State(before), State(after), "76561198000000001", settings ?? new(TellWhenHosting: false), Texts.English).Select(t => t.Title)];

    [Fact]
    public void Failures_takeovers_and_decisions_are_told_whatever_the_settings_say()
    {
        var mine = quiet with { IsMine = true, HasUnsentSave = true, Phase = Phase.Uploading };
        var failed = mine with { Phase = Phase.Problem, Message = new("Full.") };
        Assert.Equal(["Our valley: something does not work"], Told(mine, failed));
        Assert.Empty(Told(failed, mine));
        Assert.Empty(Told(mine, failed)); // Another try failed. Nobody wants to read that every minute.
        Assert.Empty(Told(failed, quiet));
        Assert.Single(Told(mine, failed));

        Assert.Equal(["Ben has taken over Our valley"], Told(mine, quiet with { Message = new(Say.TakenOverBy, "Ben") }));
        var decision = quiet with { Phase = Phase.NeedsDecision, Question = Question.PushOrPull };
        Assert.Equal(["Our valley needs your decision"], Told(quiet, decision));
        Assert.Empty(Told(decision, decision));
    }

    [Fact]
    public void Hosting_friends_are_only_told_when_wanted()
    {
        var hosted = quiet with { World = quiet.World! with { Hosting = new(Guid.NewGuid(), new("76561198000000002", "Ben"), default, HostActivity.Playing) } };
        var own = quiet with { World = quiet.World! with { Hosting = new(Guid.NewGuid(), new("76561198000000001", "Anna"), default, HostActivity.Playing) } };
        Assert.Empty(Told(quiet, hosted));
        Assert.Equal(["Ben is hosting Our valley"], Told(quiet, hosted, new()));
        Assert.Empty(Told(hosted, quiet, new()));
        Assert.Equal(["Our valley is free again"], Told(hosted, quiet, new(TellWhenFree: true)));
        Assert.Empty(Told(quiet, own, new(TellWhenFree: true)));
        Assert.Empty(Told(own, quiet, new(TellWhenFree: true)));
    }
}

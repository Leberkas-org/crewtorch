using System.Collections.Immutable;
using Crewtorch.Core;

namespace Crewtorch.Core.Tests;

/// <summary>A world with convenient steps. Every step fails the test when the rules refuse it.</summary>
sealed class Sample
{
    public static readonly SteamId Anna = new(76561198000000001), Ben = new(76561198000000002), Cleo = new(76561198000000003);

    public DateTimeOffset Now = new(2027, 1, 1, 20, 0, 0, TimeSpan.Zero);
    public WorldState State;

    public Sample() => State = WorldRules.Create(WorldId.New(), Version(VersionId.New()), Anna, Now);

    public static NewVersion Version(VersionId basedOn, RunId? run = null, string content = "c") =>
        new(VersionId.New(), basedOn, run ?? RunId.New(), "build-1", [new SaveFile("valley.save", 1, content, [content])]);

    public Decision Try(WorldCommand command)
    {
        var decision = WorldRules.Decide(State, command, Now);
        if (decision is Accepted accepted) State = accepted.Changes.Aggregate(State, WorldRules.Apply);
        return decision;
    }

    public Accepted Do(WorldCommand command) => Assert.IsType<Accepted>(Try(command));

    public Refusal Refused(WorldCommand command, RefusalCode code)
    {
        var before = State;
        var refusal = Assert.IsType<Refusal>(Try(command));
        Assert.Equal(code, refusal.Code);
        Assert.Same(before, State);
        return refusal;
    }

    public SessionId Host(SteamId who) => Do(new TakeHosting(RequestId.New(), who, SessionId.New())).Outcome.Session!.Value;

    public VersionId Play(SteamId who, RunId? run = null, string content = "c")
    {
        var version = Version(State.Head, run, content);
        Do(new CommitRun(RequestId.New(), who, State.Session!.Id, version));
        return version.Id;
    }

    public void Back(SteamId who) => Do(new HandBack(RequestId.New(), who, State.Session!.Id, State.Head));

    public SessionId TakenOver(SteamId by) => Do(new TakeOver(
        RequestId.New(), by, State.Session!.Id, SessionId.New(), HostActivity.Offline, false)).Outcome.Session!.Value;

    public VersionId SideCopy(SteamId who, VersionId basedOn)
    {
        var version = Version(basedOn);
        Do(new CommitSideCopy(RequestId.New(), who, version));
        return version.Id;
    }
}

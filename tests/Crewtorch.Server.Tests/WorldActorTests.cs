using Akka.Actor;
using Akka.Hosting;
using Akka.TestKit.Xunit2;
using Crewtorch.Core;
using Crewtorch.Server.Auth;
using Crewtorch.Server.Data;
using Crewtorch.Server.Live;
using Crewtorch.Server.Worlds;
using Microsoft.Extensions.Logging.Abstractions;

namespace Crewtorch.Server.Tests;

public class WorldActorTests : TestKit
{
    static readonly SteamId Anna = new(TestServer.Admin);
    static readonly Caller By = new(Anna, Guid.NewGuid());
    readonly Guid id = Guid.NewGuid(), group = Guid.NewGuid();
    readonly FakeStore store = new();

    sealed class FakeStore : IWorldStore
    {
        public WorldDoc? Stored;
        public Exception? FailBefore, FailAfter;
        public int Loads;

        public Task<(WorldDoc Doc, WorldState State)?> Load(Guid world)
        {
            Loads++;
            return Task.FromResult(Stored is null ? ((WorldDoc, WorldState)?)null : (Stored, WorldMapping.ToState(Stored, new Dictionary<Guid, List<FileDoc>>())));
        }

        public Task<GroupDoc?> Group(Guid group) => Task.FromResult<GroupDoc?>(new()
        {
            Id = group,
            Name = "Diggers",
            Members = [new() { SteamId = Anna.Value.ToString(), IsAdmin = true }],
        });

        public Task Replace(WorldDoc world, long expectedRevision)
        {
            if (Interlocked.Exchange(ref FailBefore, null) is { } before) throw before;
            Assert.Equal(expectedRevision, Stored!.Revision);
            Stored = world;
            return Interlocked.Exchange(ref FailAfter, null) is { } after ? throw after : Task.CompletedTask;
        }

        public Task<bool> IsFull(Guid group) => Task.FromResult(false);
        public Task Prepare(Guid group, Guid world, SaveVersion version) => Task.CompletedTask;
        public Task Create(WorldDoc world) => Task.CompletedTask;
        public Task Delete(WorldDoc world) => Task.CompletedTask;
        public Task RemoveVersion(VersionId version) => Task.CompletedTask;
    }

    sealed class Required<T>(IActorRef actor) : IRequiredActor<T>
    {
        public IActorRef ActorRef => actor;
        public Task<IActorRef> GetAsync(CancellationToken stop = default) => Task.FromResult(actor);
    }

    IActorRef Start()
    {
        var first = new NewVersion(VersionId.New(), default, RunId.New(), "b", []);
        store.Stored = WorldMapping.ToDoc(WorldRules.Create(new(id), first, Anna, DateTimeOffset.UnixEpoch), group, "Valley", "g", 1);
        return Sys.ActorOf(Props.Create(() => new WorldsActor(world => Props.Create(() => new WorldActor(world, store,
            new LiveUpdates(new Required<LiveActor>(TestActor)), new Presence(TimeProvider.System), TimeProvider.System, new RetentionSettings(),
            NullLogger<WorldActor>.Instance)))));
    }

    Task<object> Take(IActorRef worlds, TakeHosting command) =>
        worlds.Ask<object>(new Execute(id, group, By, _ => command), TimeSpan.FromSeconds(5));

    [Fact]
    public async Task Failed_write_changes_nothing()
    {
        var worlds = Start();
        store.FailBefore = new TimeoutException();
        var command = new TakeHosting(RequestId.New(), Anna, SessionId.New());
        await Assert.ThrowsAsync<TimeoutException>(() => Take(worlds, command));
        ExpectNoMsg(100); // Nobody is told about something that did not happen.
        Assert.Null(store.Stored!.Session);

        Assert.NotEmpty(Assert.IsType<Accepted>(await Take(worlds, command)).Changes);
        Assert.Equal(command.NewSession.Value, store.Stored.Session!.Id);
    }

    [Fact]
    public async Task Write_with_unknown_result_is_looked_up_again()
    {
        var worlds = Start();
        store.FailAfter = new TimeoutException();
        var command = new TakeHosting(RequestId.New(), Anna, SessionId.New());
        await Assert.ThrowsAsync<TimeoutException>(() => Take(worlds, command));
        var again = Assert.IsType<Accepted>(await Take(worlds, command));
        Assert.Empty(again.Changes);
        Assert.Equal(command.NewSession, again.Outcome.Session);
    }

    [Fact]
    public async Task Idle_world_is_unloaded_without_losing_requests()
    {
        var worlds = Start();
        var first = Take(worlds, new(RequestId.New(), Anna, SessionId.New()));
        worlds.Tell(new WorldsActor.Idle(id));
        var second = Take(worlds, new(RequestId.New(), Anna, SessionId.New()));
        Assert.IsType<Accepted>(await first);
        Assert.Equal(RefusalCode.AlreadyHosted, Assert.IsType<Refusal>(await second).Code);
        Assert.Equal(2, store.Loads);
    }
}

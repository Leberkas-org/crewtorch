using Akka.Actor;
using Akka.Hosting;
using Crewtorch.Core;
using Crewtorch.Protocol;
using Crewtorch.Server.Auth;
using Crewtorch.Server.Data;
using Crewtorch.Server.Live;
using MongoDB.Driver;

namespace Crewtorch.Server.Worlds;

/// <summary>What only the server knows when it builds a command.</summary>
sealed record Facts(bool IsAdmin, HostActivity Activity);

abstract record WorldMessage(Guid World);
sealed record AddTheWorld(Guid World, Guid Group, Caller By, RequestId Request, string Name, string Game, NewVersion First) : WorldMessage(World);
sealed record RenameTheWorld(Guid World, Guid Group, Caller By, string Name) : WorldMessage(World);
sealed record DeleteTheWorld(Guid World, Guid Group, Caller By) : WorldMessage(World);
sealed record Execute(Guid World, Guid Group, Caller By, Func<Facts, WorldCommand> Command) : WorldMessage(World);
sealed record EndForRemovedMember(Guid World, SteamId Player, SteamId RemovedBy) : WorldMessage(World);
sealed record ApplyRetention(Guid World) : WorldMessage(World);

/// <summary>
/// Handles everything that changes one world, one message after another. It writes first and updates its memory only
/// after the write succeeded. When a write fails, it forgets everything and loads again.
/// </summary>
sealed class WorldActor : ReceiveActor
{
    public static readonly TimeSpan IdleTime = TimeSpan.FromMinutes(10);

    readonly Guid id;
    readonly IWorldStore store;
    readonly LiveUpdates live;
    readonly Presence presence;
    readonly TimeProvider clock;
    readonly RetentionSettings retention;
    readonly ILogger<WorldActor> log;
    (WorldDoc Doc, WorldState State)? world;

    public WorldActor(
        Guid id, IWorldStore store, LiveUpdates live, Presence presence, TimeProvider clock, RetentionSettings retention, ILogger<WorldActor> log)
    {
        (this.id, this.store, this.live, this.presence, this.clock, this.retention, this.log) = (id, store, live, presence, clock, retention, log);
        On<AddTheWorld>(Add);
        On<RenameTheWorld>(Rename);
        On<DeleteTheWorld>(Delete);
        On<Execute>(Run);
        On<EndForRemovedMember>(EndForRemoved);
        On<ApplyRetention>(async _ =>
        {
            await Load();
            // Normally done when the member is removed. This catches what a crash at that moment has left.
            if (world is { State.Session.Host: var host } current && (await store.Group(current.Doc.GroupId))?.Find(host) is null)
                await EndForRemoved(new(id, host, host));
            await Retain();
            return Akka.Done.Instance;
        });
        Receive<ReceiveTimeout>(_ => Context.Parent.Tell(new WorldsActor.Idle(id)));
        SetReceiveTimeout(IdleTime);
    }

    // Milliseconds are what the database keeps.
    DateTimeOffset Now => DateTimeOffset.FromUnixTimeMilliseconds(clock.GetUtcNow().ToUnixTimeMilliseconds());

    void On<T>(Func<T, Task<object>> handle) => ReceiveAsync<T>(async message =>
    {
        try
        {
            Sender.Tell(await handle(message));
        }
        catch (Exception e)
        {
            world = null;
            Sender.Tell(new Status.Failure(e));
        }
        // Anybody can ask for a world that does not exist. That must not cost memory.
        if (world is null) Context.Parent.Tell(new WorldsActor.Idle(id));
    });

    async Task Load() => world ??= await store.Load(id);

    async Task<(WorldDoc Doc, WorldState State, bool IsAdmin)> Open(Guid group, SteamId by)
    {
        await Load();
        // Checked here and not only in the route, so a removed member cannot slip in a request that was already waiting.
        if (world is not { } current || current.Doc.GroupId != group || (await store.Group(group))?.Find(by) is not { } member)
            throw ProblemException.NotFound();
        return (current.Doc, current.State, member.IsAdmin);
    }

    async Task<object> Add(AddTheWorld m)
    {
        await Load();
        if ((await store.Group(m.Group))?.Find(m.By.Player) is null) throw ProblemException.NotFound();
        if (world is { } existing)
        {
            var same = existing.Doc.GroupId == m.Group
                && existing.State.Handled.Any(h => h.Id == m.Request && h.By == m.By.Player && h.What == What(m));
            return same ? existing.Doc : throw new ProblemException(409, Codes.WorldExists, "This save ID is already used.");
        }

        if (await store.IsFull(m.Group)) throw GroupFull();
        var state = WorldRules.Create(new(id), m.First, m.By.Player, Now);
        await store.Prepare(m.Group, id, state.Versions[0]);
        state = state with { Handled = [new(m.Request, m.By.Player, What(m), new(state.Head, null))] };
        var doc = WorldMapping.ToDoc(state, m.Group, m.Name, m.Game, 1);
        await store.Create(doc);
        world = (doc, state);
        live.WorldChanged(id);
        return doc;

        static string What(AddTheWorld m) => $"AddWorld {m.First.Id.Value}";
    }

    async Task<object> Rename(RenameTheWorld m)
    {
        var (doc, state, _) = await Open(m.Group, m.By.Player);
        await Save(state, doc, m.Name);
        live.WorldChanged(id);
        return world!.Value.Doc;
    }

    async Task<object> Delete(DeleteTheWorld m)
    {
        var (doc, state, isAdmin) = await Open(m.Group, m.By.Player);
        if (!isAdmin) throw ProblemException.NotAdmin();
        if (state.Session is { } session) return new Refusal(RefusalCode.AlreadyHosted, session.Host);
        await store.Delete(doc);
        world = null;
        await RemoveFiles(state.Versions.Select(v => v.Id));
        live.WorldRemoved(doc.GroupId, id);
        return Akka.Done.Instance;
    }

    async Task<object> Run(Execute m)
    {
        var (doc, state, isAdmin) = await Open(m.Group, m.By.Player);
        var activity = state.Session is { } session ? presence.Of(session.Id, Views.LastKnownContact(doc)).Activity : HostActivity.Offline;
        var command = m.Command(new(isAdmin, activity));
        var decision = WorldRules.Decide(state, command, Now);
        switch (decision)
        {
            case Refusal { Code: RefusalCode.AlreadyHosted } when command is PushSideCopy push && state.Find(push.Version) is not null:
                live.NewerProgress(id, push.Version, m.By.Player);
                break;
            case Accepted { Changes.IsEmpty: false } accepted:
                await Carry(accepted, m.By.Device);
                if (command is CommitSideCopy copy && state.Session is not null) live.NewerProgress(id, copy.Version.Id, m.By.Player);
                break;
        }
        return decision;
    }

    async Task<object> EndForRemoved(EndForRemovedMember m)
    {
        await Load();
        if (world is { State: { Session: { } session } state } && session.Host == m.Player
            && WorldRules.Decide(state, new EndSession(RequestId.New(), m.RemovedBy, session.Id, true), Now) is Accepted accepted)
            await Carry(accepted, Guid.Empty);
        return Akka.Done.Instance;
    }

    async Task Carry(Accepted accepted, Guid device)
    {
        var (doc, state) = world!.Value;
        foreach (var change in accepted.Changes)
        {
            if (change is HostingStarted && await store.IsFull(doc.GroupId)) throw GroupFull();
            if (change is VersionAdded added) await store.Prepare(doc.GroupId, id, added.Version);
        }
        await Save(accepted.Changes.Aggregate(state, WorldRules.Apply), doc, doc.Name);

        foreach (var change in accepted.Changes)
        {
            if (change is HostingEnded ended) presence.Ended(ended.Session.Id);
            if (change is HostingStarted started) presence.Started(started.Session.Id, device);
        }
        live.WorldChanged(id);
        await RemoveFiles(accepted.Changes.OfType<VersionRemoved>().Select(r => r.Version));
        try
        {
            await Retain();
        }
        catch (Exception e) when (e is MongoException or TimeoutException or ProblemException)
        {
            // The request itself is stored. Retention runs again later.
            log.LogWarning(e, "Could not apply the retention rules to world {World}.", id);
            world = null;
        }
    }

    async Task Retain()
    {
        if (world is not { } current) return;
        var expired = RetentionRules.Expired(current.State, retention, Now);
        if (expired.IsEmpty) return;
        await Save(expired.Aggregate(current.State, (s, v) => WorldRules.Apply(s, new VersionRemoved(v, VersionRemoval.Expired))), current.Doc, current.Doc.Name);
        live.WorldChanged(id);
        await RemoveFiles(expired);
    }

    async Task Save(WorldState state, WorldDoc before, string name)
    {
        var doc = WorldMapping.ToDoc(state, before.GroupId, name, before.Game, before.Revision + 1);
        await store.Replace(doc, before.Revision);
        world = (doc, state);
    }

    async Task RemoveFiles(IEnumerable<VersionId> versions)
    {
        foreach (var version in versions)
        {
            try
            {
                await store.RemoveVersion(version);
            }
            catch (Exception e) when (e is MongoException or TimeoutException)
            {
                // No world names this version any more, so cleanup finds it later.
                log.LogWarning(e, "Could not remove version {Version} yet.", version.Value);
            }
        }
    }

    internal static ProblemException GroupFull() =>
        new(409, Codes.GroupFull, "The group has used up its storage. An admin can make room by deleting old versions. The space is free a day later.");
}

/// <summary>Starts a <see cref="WorldActor"/> when it is needed and stops it when it is idle.</summary>
sealed class WorldsActor : ReceiveActor
{
    public sealed record Idle(Guid World);

    readonly Dictionary<Guid, IActorRef> running = [];
    readonly Dictionary<Guid, List<(WorldMessage Message, IActorRef Sender)>> stopping = [];

    public WorldsActor(Func<Guid, Props> props)
    {
        Receive<WorldMessage>(message =>
        {
            if (stopping.TryGetValue(message.World, out var waiting)) waiting.Add((message, Sender));
            else Forward(message, Sender, props);
        });
        Receive<Idle>(m =>
        {
            if (!running.Remove(m.World, out var child)) return;
            stopping[m.World] = [];
            child.Tell(PoisonPill.Instance);
        });
        Receive<Terminated>(m =>
        {
            var world = Guid.Parse(m.ActorRef.Path.Name);
            running.Remove(world);
            if (!stopping.Remove(world, out var waiting)) return;
            foreach (var (message, sender) in waiting) Forward(message, sender, props);
        });
    }

    void Forward(WorldMessage message, IActorRef sender, Func<Guid, Props> props)
    {
        if (!running.TryGetValue(message.World, out var child))
            running[message.World] = child = Context.Watch(Context.ActorOf(props(message.World), message.World.ToString()));
        child.Tell(message, sender);
    }
}

/// <summary>Sends requests to the worlds and turns their answers into results.</summary>
sealed class WorldGateway(IRequiredActor<WorldsActor> worlds, Views views)
{
    // Checking a very large save takes a while. The app may repeat a request at any time.
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(50);

    public async Task<object> Ask(WorldMessage message)
    {
        try
        {
            // A Status.Failure comes out of Ask as the exception it carries.
            return await worlds.ActorRef.Ask<object>(message, Patience) switch
            {
                Refusal refusal => throw await ToProblem(refusal),
                var answer => answer,
            };
        }
        catch (AskTimeoutException)
        {
            throw new ProblemException(503, Codes.TryAgain, "The server is still busy with this save. Try again.");
        }
    }

    public async Task<Protocol.Done> Run(Guid group, Guid world, Caller by, Func<Facts, WorldCommand> command)
    {
        var accepted = (Accepted)await Ask(new Execute(world, group, by, command));
        return new(accepted.Outcome.Head.Value, accepted.Outcome.Session?.Value);
    }

    async Task<ProblemException> ToProblem(Refusal refusal)
    {
        var (status, title) = refusal.Code switch
        {
            RefusalCode.AlreadyHosted => (409, "Somebody is hosting this save."),
            RefusalCode.HostBusy => (409, "The host is still busy."),
            RefusalCode.HostUnknown => (409, "The server has just started and does not know yet what the host is doing. Try again shortly."),
            RefusalCode.NotHosting => (409, "You are no longer hosting this save."),
            RefusalCode.SessionChanged => (409, "The host has changed."),
            RefusalCode.HeadMoved => (409, "There is a newer version of this save."),
            RefusalCode.LastVersionMissing => (409, "The last save has not arrived yet."),
            RefusalCode.NotAdmin => (403, "Only an admin can do this."),
            RefusalCode.VersionNotFound => (404, "This version no longer exists."),
            RefusalCode.NotASideCopy => (409, "This version was continued already."),
            RefusalCode.IsHead => (409, "This is the current version of the save."),
            RefusalCode.RequestIdReused => (409, "This request ID was already used for something else."),
            RefusalCode.VersionExists => (409, "This version ID is already used."),
            _ => (409, "This is not possible."),
        };
        return new(new(title, status, refusal.Code.ToString(),
            refusal.Host is { } host ? await views.Player(host, default) : null, refusal.Activity, refusal.Head?.Value));
    }
}

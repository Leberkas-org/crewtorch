using System.Collections.Immutable;
using Akka.Actor;
using Crewtorch.Client.Files;
using Crewtorch.Client.Server;
using Crewtorch.Client.Worlds;
using Crewtorch.Core;
using Crewtorch.Games;
using Crewtorch.Protocol;

namespace Crewtorch.Client;

sealed record ServerParts(
    ServerApi Api, SteamId Player, Transfers Transfers, SaveFiles Files, TimeProvider Clock, Func<Game, IGameWatch> Watch,
    Func<string, Game?> Games, Action<LiveMessage> Send, Action<ClientState> Publish, TimeSpan LookEvery);

/// <summary>Keeps what the server said last, and one <see cref="SharedWorldActor"/> per world of a known game.</summary>
sealed class ServerActor : ReceiveActor, IWithTimers
{
    public sealed record Line(bool IsOnline, string? Problem);
    public sealed record ForWorld(Guid World, object Message);

    sealed record ReadAgain(Guid World);

    readonly AccountFolder folder;
    readonly Func<bool> uploadOnlyAtEnd;
    readonly ServerParts parts;
    readonly Dictionary<Guid, IActorRef> actors = [];
    readonly Dictionary<Guid, World> worlds = [];
    /// <summary>Worlds whose notes cannot be read, and why. Nothing of them may be touched.</summary>
    readonly Dictionary<Guid, string> unreadable = [];
    ClientState state = ClientState.Start;
    bool hasSnapshot;

    public ITimerScheduler Timers { get; set; } = null!;

    public ServerActor(AccountFolder folder, Func<bool> uploadOnlyAtEnd, ServerParts parts)
    {
        (this.folder, this.uploadOnlyAtEnd, this.parts) = (folder, uploadOnlyAtEnd, parts);
        Receive<ReadAgain>(m =>
        {
            Load(m.World);
            if (hasSnapshot || actors.ContainsKey(m.World)) Update(m.World);
        });
        Receive<Line>(m =>
        {
            if (!m.IsOnline) hasSnapshot = false;
            Publish(state with { IsOnline = m.IsOnline, Problem = m.Problem, HasSnapshot = hasSnapshot });
            foreach (var id in actors.Keys) Tell(id);
        });
        Receive<Snapshot>(m =>
        {
            hasSnapshot = true;
            worlds.Clear();
            foreach (var world in m.Worlds) worlds[world.Id] = world;
            // The actors answer a moment later. Until then nobody should see a world without its state.
            Publish(state with { Groups = m.Groups, HasSnapshot = true, Worlds = state.Worlds.ToImmutableDictionary(w => w.Key, w => w.Value with { World = worlds.GetValueOrDefault(w.Key) }) });
            foreach (var id in worlds.Keys.Union(actors.Keys).ToList()) Update(id);
        });
        Receive<WorldChanged>(m => { worlds[m.World.Id] = m.World; Update(m.World.Id); });
        Receive<WorldRemoved>(m => { worlds.Remove(m.WorldId); Update(m.WorldId); });
        Receive<GroupChanged>(m => Publish(state with
        {
            Groups = state.Groups.FindIndex(g => g.Id == m.Group.Id) is >= 0 and var index ? state.Groups.SetItem(index, m.Group) : state.Groups.Add(m.Group),
        }));
        Receive<GroupRemoved>(m =>
        {
            Publish(state with { Groups = state.Groups.RemoveAll(g => g.Id == m.GroupId) });
            foreach (var world in worlds.Values.Where(w => w.GroupId == m.GroupId).ToList()) { worlds.Remove(world.Id); Update(world.Id); }
        });
        Receive<NewerProgressExists>(m =>
        {
            if (state.Worlds.TryGetValue(m.WorldId, out var status))
                Publish(state with { Worlds = state.Worlds.SetItem(m.WorldId, status with { Message = Newer(m) }) });
            newer[m.WorldId] = m;
        });
        Receive<LiveMessage>(_ => { });
        Receive<WorldStatus>(status =>
        {
            if (status.World is null) status = status with { World = worlds.GetValueOrDefault(status.WorldId) };
            if (!status.IsMine) newer.Remove(status.WorldId);
            else if (status.Message is null && newer.TryGetValue(status.WorldId, out var m)) status = status with { Message = Newer(m) };
            var isGone = !worlds.ContainsKey(status.WorldId) && hasSnapshot && status.Phase == Phase.Idle && status.Message is null;
            Publish(state with { Worlds = isGone ? state.Worlds.Remove(status.WorldId) : state.Worlds.SetItem(status.WorldId, status) });
        });
        Receive<ForWorld>(m =>
        {
            if (actors.TryGetValue(m.World, out var actor)) actor.Forward(m.Message);
            else Sender.Tell(new SharedWorldActor.Answer("This world is not known, or this app does not support its game yet."));
        });
    }

    readonly Dictionary<Guid, NewerProgressExists> newer = [];

    static string Newer(NewerProgressExists m) =>
        $"{m.Player.DisplayName ?? m.Player.SteamId} has a save of this world with progress of their own. Agree with them before you play on.";

    protected override void PreStart()
    {
        // Unfinished work continues even before the server can be reached.
        foreach (var id in folder.Worlds()) Load(id);
    }

    void Load(Guid id)
    {
        unreadable.Remove(id);
        try
        {
            if (folder.Read(id) is { } notes) Start(notes);
        }
        catch (InvalidDataException)
        {
            unreadable[id] = $"The notes about this world on this PC are damaged. Nothing was changed. Its files are in {folder.WorldFolder(id)}.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            unreadable[id] = $"The notes about this world cannot be read right now: {e.Message}";
            Timers.StartSingleTimer(id, new ReadAgain(id), TimeSpan.FromSeconds(2));
        }
    }

    void Publish(ClientState next)
    {
        state = next;
        parts.Publish(next);
    }

    void Update(Guid id)
    {
        if (unreadable.TryGetValue(id, out var why))
        {
            if (worlds.TryGetValue(id, out var broken)) Publish(state with { Worlds = state.Worlds.SetItem(id, new(id, broken.GroupId, broken, Phase.Problem, false, why)) });
            return;
        }
        if (worlds.TryGetValue(id, out var world) && !actors.ContainsKey(id)) Start(new Notes(id, world.GroupId, world.Game));
        if (actors.ContainsKey(id)) Tell(id);
        else if (world is not null) Publish(state with { Worlds = state.Worlds.SetItem(id, new(id, world.GroupId, world, Phase.Idle, false, "This app does not support this game yet.")) });
        else Publish(state with { Worlds = state.Worlds.Remove(id) });
    }

    void Start(Notes notes)
    {
        if (parts.Games(notes.Game) is not { } game) return;
        var self = Self;
        var world = new WorldParts(game, parts.Player, parts.Api, parts.Transfers, parts.Files, parts.Watch(game), parts.Clock,
            status => self.Tell(status), parts.Send, uploadOnlyAtEnd, parts.LookEvery);
        var where = folder.WorldFolder(notes.WorldId);
        actors[notes.WorldId] = Context.ActorOf(Props.Create(() => new SharedWorldActor(notes, where, world)), notes.WorldId.ToString());
    }

    void Tell(Guid id)
    {
        var world = worlds.GetValueOrDefault(id);
        actors[id].Tell(new SharedWorldActor.ServerSays(world, state.IsOnline && hasSnapshot, hasSnapshot && world is null));
    }
}


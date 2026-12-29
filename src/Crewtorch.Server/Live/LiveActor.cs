using System.Threading.Channels;
using Akka.Actor;
using Akka.Hosting;
using Crewtorch.Core;
using Crewtorch.Protocol;
using Crewtorch.Server.Data;
using MongoDB.Driver;

namespace Crewtorch.Server.Live;

/// <summary>One open WebSocket. Completing the channel closes it, and <c>Cut</c> ends it even when the app no longer reads.</summary>
sealed record Connection(Guid Id, SteamId Player, Guid Device, ChannelWriter<LiveMessage> Out, CancellationTokenSource Cut);

/// <summary>What the rest of the server tells connected apps.</summary>
sealed class LiveUpdates(IRequiredActor<LiveActor> actor)
{
    public void Connected(Connection connection) => actor.ActorRef.Tell(connection);
    public void Disconnected(Guid connection) => actor.ActorRef.Tell(new LiveActor.Disconnected(connection));
    public void Received(Connection from, LiveMessage message) => actor.ActorRef.Tell(new LiveActor.Received(from, message));
    public void WorldChanged(Guid world) => actor.ActorRef.Tell(new LiveActor.WorldChanged(world));
    public void WorldRemoved(Guid group, Guid world) => actor.ActorRef.Tell(new LiveActor.WorldRemoved(group, world));
    public void GroupChanged(Guid group) => actor.ActorRef.Tell(new LiveActor.GroupChanged(group));
    public void MemberAdded(Guid group, SteamId player) => actor.ActorRef.Tell(new LiveActor.MemberAdded(group, player));
    public void MemberRemoved(Guid group, SteamId player) => actor.ActorRef.Tell(new LiveActor.MemberRemoved(group, player));
    public void PlayerRenamed(SteamId player) => actor.ActorRef.Tell(new LiveActor.PlayerRenamed(player));
    public void DeviceRevoked(Guid device) => actor.ActorRef.Tell(new LiveActor.DeviceRevoked(device));
    public void NewerProgress(Guid world, VersionId version, SteamId by) => actor.ActorRef.Tell(new LiveActor.NewerProgress(world, version, by));
    public void Tick() => actor.ActorRef.Tell(LiveActor.Tick.Instance);
}

/// <summary>
/// Knows the open connections and sends them changes. It reads the current data for every message, so what it sends is
/// never older than what caused it.
/// </summary>
sealed class LiveActor : ReceiveActor
{
    public sealed record Disconnected(Guid Connection);
    public sealed record Received(Connection From, LiveMessage Message);
    public sealed record WorldChanged(Guid World);
    public sealed record WorldRemoved(Guid Group, Guid World);
    public sealed record GroupChanged(Guid Group);
    public sealed record MemberAdded(Guid Group, SteamId Player);
    public sealed record MemberRemoved(Guid Group, SteamId Player);
    public sealed record PlayerRenamed(SteamId Player);
    public sealed record DeviceRevoked(Guid Device);
    public sealed record NewerProgress(Guid World, VersionId Version, SteamId By);
    public sealed class Tick { public static readonly Tick Instance = new(); }

    static readonly TimeSpan PingEvery = TimeSpan.FromSeconds(30);
    const int MostPerPlayer = 10;

    readonly Database db;
    readonly Views views;
    readonly Presence presence;
    readonly TimeProvider clock;
    readonly Dictionary<Guid, (Connection Connection, DateTimeOffset LastHeard)> connections = [];
    readonly Dictionary<Guid, HostActivity> shown = [];
    readonly Dictionary<Guid, (Guid Session, NewerProgressExists Message)> untold = [];
    DateTimeOffset lastPing;

    public LiveActor(Database db, Views views, Presence presence, TimeProvider clock, ILogger<LiveActor> log)
    {
        (this.db, this.views, this.presence, this.clock) = (db, views, presence, clock);

        // When reading fails, apps would keep an old state. Closing makes them reconnect and get everything again.
        void On<T>(Func<T, Task> handle) => ReceiveAsync<T>(async message =>
        {
            try { await handle(message); }
            catch (Exception e) when (e is MongoException or TimeoutException)
            {
                log.LogWarning(e, "Could not read the current state for connected apps.");
                foreach (var id in connections.Keys.ToList()) Close(id);
            }
        });

        On<Connection>(async connection =>
        {
            var others = connections.Values.Where(c => c.Connection.Player == connection.Player).OrderBy(c => c.LastHeard).ToList();
            if (others.Count >= MostPerPlayer) Close(others[0].Connection.Id);
            connections[connection.Id] = (connection, clock.GetUtcNow());
            // The device may have been revoked after the request was accepted.
            if (!await db.Devices.Find(d => d.Id == connection.Device).AnyAsync()) { Close(connection.Id); return; }
            presence.Contact(connection.Device);
            await SendSnapshot(connection);
        });
        Receive<Disconnected>(m => { connections.Remove(m.Connection); });
        On<Received>(OnReceived);
        On<WorldChanged>(m => SendWorld(m.World));
        On<WorldRemoved>(async m =>
        {
            shown.Remove(m.World);
            await SendToGroup(m.Group, new Protocol.WorldRemoved(m.Group, m.World));
        });
        On<GroupChanged>(m => SendGroup(m.Group));
        On<MemberAdded>(async m =>
        {
            await SendGroup(m.Group);
            foreach (var connection in Of(m.Player)) await SendSnapshot(connection);
        });
        On<MemberRemoved>(async m =>
        {
            foreach (var connection in Of(m.Player)) Send(connection, new GroupRemoved(m.Group));
            await SendGroup(m.Group);
        });
        On<PlayerRenamed>(async m =>
        {
            var groups = await db.Groups.Find(g => g.Members.Any(x => x.SteamId == m.Player.Text())).ToListAsync();
            var members = groups.SelectMany(g => g.Members).Select(x => x.SteamId).ToHashSet();
            foreach (var (connection, _) in connections.Values.Where(c => members.Contains(c.Connection.Player.Text())).ToList())
                await SendSnapshot(connection);
        });
        Receive<DeviceRevoked>(m =>
        {
            foreach (var id in connections.Values.Where(c => c.Connection.Device == m.Device).Select(c => c.Connection.Id).ToList()) Close(id);
        });
        On<NewerProgress>(async m =>
        {
            var world = await db.Worlds.Find(w => w.Id == m.World).FirstOrDefaultAsync();
            if (world?.Session is not { } session || session.Host == m.By.Text()) return;
            var player = await views.Player(m.By, default);
            var message = new NewerProgressExists(m.World, m.Version.Value, player);
            untold[m.World] = (session.Id, message);
            foreach (var connection in Of(Wire.SteamId(session.Host))) Send(connection, message);
        });
        On<Tick>(OnTick);
    }

    async Task OnReceived(Received m)
    {
        if (!connections.ContainsKey(m.From.Id)) return;
        connections[m.From.Id] = (m.From, clock.GetUtcNow());
        presence.Contact(m.From.Device);
        if (m.Message is not HostStatus status) return;

        var player = m.From.Player.Text();
        var world = await db.Worlds.Find(w => w.Id == status.WorldId).FirstOrDefaultAsync();
        if (world?.Session is not { } session || session.Id != status.SessionId || session.Host != player) return;
        var contact = Views.LastKnownContact(world);
        var before = presence.Of(new(session.Id), contact);
        presence.Report(status, m.From.Device);
        if (presence.Of(new(session.Id), contact) != before) await SendWorld(world.Id);
    }

    async Task OnTick(Tick _)
    {
        var now = clock.GetUtcNow();
        foreach (var (id, (_, lastHeard)) in connections.ToList())
            if (now - lastHeard >= Presence.OfflineAfter) Close(id);
        if (now - lastPing >= PingEvery)
        {
            lastPing = now;
            foreach (var (connection, _) in connections.Values.ToList()) Send(connection, new Ping());
        }

        // Hosts become offline by time alone, without a message.
        foreach (var world in await db.Worlds.Find(w => w.Session != null).ToListAsync())
        {
            var activity = presence.Of(new(world.Session!.Id), Views.LastKnownContact(world)).Activity;
            if (!shown.TryGetValue(world.Id, out var last) || last != activity) await SendWorld(world.Id);
        }
    }

    async Task SendSnapshot(Connection to)
    {
        var groups = await views.GroupsOf(to.Player, default);
        var worlds = await views.WorldsOf(groups.Select(g => g.Id), default);
        Send(to, new Snapshot(groups, worlds));

        // A host who was offline when it happened hears it now.
        foreach (var world in worlds.Where(w => w.Hosting?.Host.SteamId == to.Player.Text()))
            if (untold.TryGetValue(world.Id, out var newer) && newer.Session == world.Hosting!.SessionId) Send(to, newer.Message);
    }

    async Task SendWorld(Guid id)
    {
        if (await db.Worlds.Find(w => w.Id == id).FirstOrDefaultAsync() is not { } doc) return;
        var world = await views.World(doc, default);
        if (world.Hosting is { } hosting)
            shown[id] = hosting.Activity;
        else
        {
            shown.Remove(id);
            untold.Remove(id);
        }
        await SendToGroup(doc.GroupId, new Protocol.WorldChanged(world));
    }

    async Task SendGroup(Guid id)
    {
        if (await db.Groups.Find(g => g.Id == id).FirstOrDefaultAsync() is { } group)
            Send(group, new Protocol.GroupChanged(await views.Group(group, default)));
    }

    async Task SendToGroup(Guid id, LiveMessage message)
    {
        if (await db.Groups.Find(g => g.Id == id).FirstOrDefaultAsync() is { } group) Send(group, message);
    }

    void Send(GroupDoc group, LiveMessage message)
    {
        foreach (var (connection, _) in connections.Values.Where(c => group.Find(c.Connection.Player) is not null).ToList()) Send(connection, message);
    }

    void Send(Connection to, LiveMessage message)
    {
        // An app that cannot keep up reconnects and gets a new snapshot.
        if (!to.Out.TryWrite(message)) Close(to.Id);
    }

    void Close(Guid id)
    {
        if (!connections.Remove(id, out var entry)) return;
        entry.Connection.Out.TryComplete();
        entry.Connection.Cut.CancelAfter(TimeSpan.FromSeconds(5));
    }

    List<Connection> Of(SteamId player) => [.. connections.Values.Select(c => c.Connection).Where(c => c.Player == player)];

    protected override void PostStop()
    {
        foreach (var id in connections.Keys.ToList()) Close(id);
        base.PostStop();
    }
}

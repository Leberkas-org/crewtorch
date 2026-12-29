using System.Collections.Immutable;
using Crewtorch.Core;
using Crewtorch.Protocol;
using Crewtorch.Server.Data;
using Crewtorch.Server.Storage;
using MongoDB.Driver;

namespace Crewtorch.Server.Live;

/// <summary>Builds what players see from the stored data and the presence of the hosts.</summary>
sealed class Views(Database db, Presence presence, ChunkStore chunks, ServerSettings settings)
{
    public async Task<ImmutableList<Group>> GroupsOf(SteamId player, CancellationToken stop) =>
        await ToGroups(await db.Groups.Find(g => g.Members.Any(m => m.SteamId == player.Text())).ToListAsync(stop), stop);

    public async Task<Group> Group(GroupDoc group, CancellationToken stop) => (await ToGroups([group], stop))[0];

    public async Task<ImmutableList<World>> WorldsOf(IEnumerable<Guid> groups, CancellationToken stop) =>
        await ToWorlds(await db.Worlds.Find(w => groups.Contains(w.GroupId)).SortBy(w => w.NameKey).ToListAsync(stop), stop);

    public async Task<World> World(WorldDoc world, CancellationToken stop) => (await ToWorlds([world], stop))[0];

    public async Task<ImmutableList<Protocol.Version>> Versions(WorldDoc world, CancellationToken stop)
    {
        var players = await Players(world.Versions.Select(v => v.Author), stop);
        var files = await Files(world.Versions.Select(v => v.Id), stop);
        return [.. Enumerable.Reverse(world.Versions).Select(v => ToVersion(v, files, players))];
    }

    public async Task<Player> Player(SteamId player, CancellationToken stop) => (await Players([player.Text()], stop))(player.Text());

    public static DateTimeOffset LastKnownContact(WorldDoc world)
    {
        var saved = world.Versions.Find(v => v.Id == world.Head)!;
        return saved.Author == world.Session!.Host && saved.CreatedAt > world.Session.StartedAt ? saved.CreatedAt : world.Session.StartedAt;
    }

    async Task<ImmutableList<Group>> ToGroups(List<GroupDoc> groups, CancellationToken stop)
    {
        var players = await Players(groups.SelectMany(g => g.Members).Select(m => m.SteamId), stop);
        var result = ImmutableList<Group>.Empty;
        foreach (var group in groups)
            result = result.Add(new(group.Id, group.Name, [.. group.Members.Select(m => new Member(players(m.SteamId), m.IsAdmin))],
                await chunks.UsedBytes(group.Id, stop), settings.GroupLimitBytes));
        return result;
    }

    async Task<ImmutableList<World>> ToWorlds(List<WorldDoc> worlds, CancellationToken stop)
    {
        var heads = worlds.ToDictionary(w => w.Id, w => w.Versions.Find(v => v.Id == w.Head)!);
        var players = await Players(heads.Values.Select(h => h.Author).Concat(worlds.Select(w => LastPlayed(w).Author))
            .Concat(worlds.Where(w => w.Session is not null).Select(w => w.Session!.Host)), stop);
        var files = await Files(heads.Values.Select(h => h.Id), stop);
        return [.. worlds.Select(w =>
        {
            var played = LastPlayed(w);
            return new World(w.Id, w.GroupId, w.Name, w.Game, ToVersion(heads[w.Id], files, players),
                players(played.Author), played.CreatedAt, ToHosting(w, players));
        })];
    }

    /// <summary>A restored version was not played by the person who restored it.</summary>
    static VersionEntry LastPlayed(WorldDoc world) =>
        world.Versions.Where(v => v.Kind == VersionKind.Run).MaxBy(v => v.CreatedAt) ?? world.Versions.Find(v => v.Id == world.Head)!;

    Hosting? ToHosting(WorldDoc world, Func<string, Player> players)
    {
        if (world.Session is not { } session) return null;
        var seen = presence.Of(new(session.Id), LastKnownContact(world));
        return new(session.Id, players(session.Host), session.StartedAt, seen.Activity, seen.Players, seen.LastSaveAt, seen.LastContactAt);
    }

    static Protocol.Version ToVersion(VersionEntry v, Dictionary<Guid, List<FileDoc>> files, Func<string, Player> players) =>
        new(v.Id, players(v.Author), v.CreatedAt, v.GameBuild,
            [.. files.GetValueOrDefault(v.Id, []).Select(f => new FileEntry(f.Path, f.Size, f.Sha256, [.. f.Chunks]))], v.Kind, v.Pinned,
            v.ParentId, v.Progress);

    async Task<Dictionary<Guid, List<FileDoc>>> Files(IEnumerable<Guid> versions, CancellationToken stop) =>
        (await db.Versions.Find(v => versions.Contains(v.Id)).ToListAsync(stop)).ToDictionary(v => v.Id, v => v.Files);

    async Task<Func<string, Player>> Players(IEnumerable<string> ids, CancellationToken stop)
    {
        var wanted = ids.Distinct().ToList();
        var names = (await db.Users.Find(u => wanted.Contains(u.SteamId)).ToListAsync(stop)).ToDictionary(u => u.SteamId, u => u.DisplayName);
        return id => new(id, names.GetValueOrDefault(id));
    }
}

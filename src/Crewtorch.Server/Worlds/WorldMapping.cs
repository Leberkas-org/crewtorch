using Crewtorch.Core;
using Crewtorch.Server.Data;

namespace Crewtorch.Server.Worlds;

/// <summary>Between the stored documents and the state the rules work with.</summary>
static class WorldMapping
{
    public static WorldState ToState(WorldDoc doc, IReadOnlyDictionary<Guid, List<FileDoc>> files) => new(
        new(doc.Id),
        new(doc.Head),
        doc.Session is { } s ? new(new(s.Id), Wire.SteamId(s.Host), s.StartedAt) : null,
        [.. doc.Versions.Select(v => new SaveVersion(
            new(v.Id), v.ParentId is { } parent ? new(parent) : null, new(v.RunId), Wire.SteamId(v.Author), v.CreatedAt, v.GameBuild,
            [.. files.GetValueOrDefault(v.Id, []).Select(f => new SaveFile(f.Path, f.Size, f.Sha256, [.. f.Chunks]))],
            v.Kind, v.KindSince, v.Pinned, v.Progress))],
        [.. doc.Handled.Select(h => new HandledRequest(
            new(h.Id), Wire.SteamId(h.By), h.What, new(new(h.Head), h.Session is { } session ? new(session) : null)))]);

    public static WorldDoc ToDoc(WorldState state, Guid group, string name, string game, long revision) => new()
    {
        Id = state.Id.Value,
        GroupId = group,
        Name = name,
        NameKey = name.ToLowerInvariant(),
        Game = game,
        Revision = revision,
        Head = state.Head.Value,
        Session = state.Session is { } s ? new() { Id = s.Id.Value, Host = s.Host.Text(), StartedAt = s.StartedAt.UtcDateTime } : null,
        Versions = [.. state.Versions.Select(v => new VersionEntry
        {
            Id = v.Id.Value,
            ParentId = v.ParentId?.Value,
            RunId = v.RunId.Value,
            Author = v.Author.Text(),
            CreatedAt = v.CreatedAt.UtcDateTime,
            GameBuild = v.GameBuild,
            Kind = v.Kind,
            KindSince = v.KindSince.UtcDateTime,
            Pinned = v.Pinned,
            Progress = v.Progress,
        })],
        Handled = [.. state.Handled.Select(h => new HandledDoc
        {
            Id = h.Id.Value,
            By = h.By.Text(),
            What = h.What,
            Head = h.Outcome.Head.Value,
            Session = h.Outcome.Session?.Value,
        })],
    };

    public static List<FileDoc> ToDocs(IEnumerable<SaveFile> files) =>
        [.. files.Select(f => new FileDoc { Path = f.Path, Size = f.Size, Sha256 = f.Sha256, Chunks = [.. f.Chunks] })];
}

using Crewtorch.Core;
using Crewtorch.Server.Data;
using Crewtorch.Server.Storage;
using MongoDB.Driver;

namespace Crewtorch.Server.Worlds;

interface IWorldStore
{
    Task<(WorldDoc Doc, WorldState State)?> Load(Guid world);
    Task<GroupDoc?> Group(Guid group);
    Task<bool> IsFull(Guid group);

    /// <summary>Checks the data of a new version and stores its file list. Repeating it does no harm.</summary>
    Task Prepare(Guid group, Guid world, SaveVersion version);
    Task Create(WorldDoc world);

    /// <summary>Writes the whole world in one step, if nobody else has changed it since <paramref name="expectedRevision"/>.</summary>
    Task Replace(WorldDoc world, long expectedRevision);
    Task Delete(WorldDoc world);
    Task RemoveVersion(VersionId version);
}

sealed class WorldStore(Database db, ChunkStore chunks, ServerSettings settings, TimeProvider clock) : IWorldStore
{
    public async Task<(WorldDoc, WorldState)?> Load(Guid world)
    {
        if (await db.Worlds.Find(w => w.Id == world).FirstOrDefaultAsync() is not { } doc) return null;
        var files = await db.Versions.Find(v => v.WorldId == world).ToListAsync();
        return (doc, WorldMapping.ToState(doc, files.ToDictionary(v => v.Id, v => v.Files)));
    }

    public async Task<GroupDoc?> Group(Guid group) => await db.Groups.Find(g => g.Id == group).FirstOrDefaultAsync();

    public async Task<bool> IsFull(Guid group) => await chunks.UsedBytes(group, default) >= settings.GroupLimitBytes;

    public async Task Prepare(Guid group, Guid world, SaveVersion version)
    {
        if (version.Files.IsEmpty) throw new ProblemException(409, Codes.DataMissing, "The files of this version are missing.");
        await chunks.Verify(group, version.Files, default);

        var doc = new VersionDoc
        {
            Id = version.Id.Value,
            GroupId = group,
            WorldId = world,
            TouchedAt = clock.GetUtcNow().UtcDateTime,
            Files = WorldMapping.ToDocs(version.Files),
        };
        try
        {
            await db.Versions.InsertOneAsync(doc);
        }
        catch (MongoWriteException e) when (e.IsDuplicateKey())
        {
            // An earlier attempt got this far. It may only be continued with exactly the same content.
            var earlier = await db.Versions.FindOneAndUpdateAsync(v => v.Id == doc.Id && v.WorldId == world,
                Builders<VersionDoc>.Update.Max(v => v.TouchedAt, doc.TouchedAt));
            if (earlier is null || !Same(earlier.Files, doc.Files))
                throw new ProblemException(409, nameof(RefusalCode.VersionExists), "This version ID is already used.");
        }
    }

    public async Task Create(WorldDoc world)
    {
        try
        {
            await db.Worlds.InsertOneAsync(world);
        }
        catch (MongoWriteException e) when (e.IsDuplicateKey())
        {
            // Never remove the version here: another attempt of the same request may have stored the world with it.
            // If nobody did, cleanup finds the version later.
            throw await db.Worlds.Find(w => w.Id == world.Id).AnyAsync()
                ? new ProblemException(503, Codes.TryAgain, "The world was stored by another request. Try again.")
                : NameTaken();
        }
    }

    public async Task Replace(WorldDoc world, long expectedRevision)
    {
        try
        {
            var result = await db.Worlds.ReplaceOneAsync(w => w.Id == world.Id && w.Revision == expectedRevision, world);
            if (result.MatchedCount == 0) throw new ProblemException(503, Codes.TryAgain, "The world was changed elsewhere. Try again.");
        }
        catch (MongoWriteException e) when (e.IsDuplicateKey())
        {
            throw NameTaken();
        }
    }

    public async Task Delete(WorldDoc world)
    {
        var result = await db.Worlds.DeleteOneAsync(w => w.Id == world.Id && w.Revision == world.Revision);
        if (result.DeletedCount == 0) throw new ProblemException(503, Codes.TryAgain, "The world was changed elsewhere. Try again.");
    }

    public Task RemoveVersion(VersionId version) => chunks.RemoveVersion(version.Value, null, default);

    static ProblemException NameTaken() => new(409, Codes.NameTaken, "The group already has a world with this name.");

    static bool Same(List<FileDoc> a, List<FileDoc> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Path == p.Second.Path && p.First.Size == p.Second.Size
            && p.First.Sha256 == p.Second.Sha256 && p.First.Chunks.SequenceEqual(p.Second.Chunks));
}

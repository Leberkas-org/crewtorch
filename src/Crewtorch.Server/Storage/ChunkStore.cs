using System.Collections.Immutable;
using System.Security.Cryptography;
using Crewtorch.Core;
using Crewtorch.Server.Data;
using MongoDB.Driver;

namespace Crewtorch.Server.Storage;

sealed class ChunkStore(Database db, TimeProvider clock)
{
    public static readonly TimeSpan KeepUnused = TimeSpan.FromHours(24);

    DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>Also marks the chunks that exist as used, so cleanup leaves them alone while the rest is uploaded.</summary>
    public async Task<ImmutableList<string>> FindMissing(Guid group, IReadOnlyCollection<string> hashes, CancellationToken stop)
    {
        var wanted = hashes.Distinct().ToList();
        await Touch(group, wanted, stop);
        var stored = await Sizes(group, wanted, stop);
        return [.. wanted.Where(h => !stored.ContainsKey(h))];
    }

    public Task Touch(Guid group, IEnumerable<string> hashes, CancellationToken stop) =>
        db.Chunks.UpdateManyAsync(
            Builders<ChunkDoc>.Filter.In(c => c.Id, hashes.Distinct().Select(h => ChunkDoc.IdOf(group, h))),
            Builders<ChunkDoc>.Update.Max(c => c.TouchedAt, Now), cancellationToken: stop);

    public async Task Put(Guid group, string hash, byte[] data, CancellationToken stop)
    {
        if (Convert.ToHexStringLower(SHA256.HashData(data)) != hash)
            throw new ProblemException(422, Codes.DataDamaged, "The data does not match its hash.");
        try
        {
            await db.Chunks.InsertOneAsync(new()
            {
                Id = ChunkDoc.IdOf(group, hash),
                GroupId = group,
                Hash = hash,
                Size = data.Length,
                TouchedAt = Now,
                Data = data,
            }, cancellationToken: stop);
        }
        catch (MongoWriteException e) when (e.IsDuplicateKey())
        {
            await Touch(group, [hash], stop);
        }
    }

    public async Task<byte[]?> Get(Guid group, string hash, CancellationToken stop) =>
        await db.Chunks.Find(c => c.Id == ChunkDoc.IdOf(group, hash)).Project(c => c.Data).FirstOrDefaultAsync(stop);

    /// <summary>Makes sure that every file can be put together again exactly, and keeps its chunks from being cleaned up.</summary>
    public async Task Verify(Guid group, IReadOnlyCollection<SaveFile> files, CancellationToken stop)
    {
        var missing = await FindMissing(group, [.. files.SelectMany(f => f.Chunks)], stop);
        if (!missing.IsEmpty) throw new ProblemException(409, Codes.DataMissing, "Some data has not arrived yet.", missing);
        foreach (var file in files)
            if (await Problem(group, file, stop) is not null)
                throw new ProblemException(422, Codes.DataDamaged, "A file does not match its hash.");
    }

    /// <returns>What is wrong with the stored file, or null.</returns>
    public async Task<string?> Problem(Guid group, SaveFile file, CancellationToken stop)
    {
        using var whole = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long size = 0;
        foreach (var hash in file.Chunks)
        {
            if (await Get(group, hash, stop) is not { } data) return "data is missing";
            if (Convert.ToHexStringLower(SHA256.HashData(data)) != hash) return "data is damaged";
            size += data.Length;
            whole.AppendData(data);
        }
        return size == file.Size && Convert.ToHexStringLower(whole.GetHashAndReset()) == file.Sha256 ? null : "the file does not match its hash";
    }

    public async Task<long> UsedBytes(Guid group, CancellationToken stop)
    {
        var result = await db.Chunks.Aggregate().Match(c => c.GroupId == group)
            .Group(c => c.GroupId, g => new { Bytes = g.Sum(c => (long)c.Size) }).FirstOrDefaultAsync(stop);
        return result?.Bytes ?? 0;
    }

    async Task<Dictionary<string, int>> Sizes(Guid group, IEnumerable<string> hashes, CancellationToken stop) =>
        (await db.Chunks.Find(c => c.GroupId == group && hashes.Contains(c.Hash))
            .Project(c => new { c.Hash, c.Size }).ToListAsync(stop)).ToDictionary(c => c.Hash, c => c.Size);

    /// <summary>Removes versions no world knows and chunks no version uses, both only after a day without use.</summary>
    public async Task<(long Versions, long Chunks)> CleanUp(CancellationToken stop)
    {
        var limit = Now - KeepUnused;
        long versions = 0, chunks = 0;

        var oldVersions = await db.Versions.Find(v => v.TouchedAt < limit).Project(v => new { v.Id, v.WorldId }).ToListAsync(stop);
        foreach (var world in oldVersions.GroupBy(v => v.WorldId))
        {
            var known = await db.Worlds.Find(w => w.Id == world.Key).Project(w => w.Versions).FirstOrDefaultAsync(stop) ?? [];
            foreach (var version in world.Where(v => known.TrueForAll(k => k.Id != v.Id)))
                if (await RemoveVersion(version.Id, limit, stop)) versions++;
        }

        // The time is part of the delete filter: a chunk that was touched since the search stays.
        var unused = await db.Chunks.Find(c => c.TouchedAt < limit)
            .Project(c => new { c.GroupId, c.Hash }).ToListAsync(stop);
        foreach (var group in unused.GroupBy(c => c.GroupId))
        {
            var used = new HashSet<string>();
            await db.Versions.Find(v => v.GroupId == group.Key).Project(v => v.Files)
                .ForEachAsync(files => used.UnionWith(files.SelectMany(f => f.Chunks)), stop);
            foreach (var part in group.Where(c => !used.Contains(c.Hash)).Chunk(500))
            {
                var ids = part.Select(c => ChunkDoc.IdOf(c.GroupId, c.Hash));
                chunks += (await db.Chunks.DeleteManyAsync(c => ids.Contains(c.Id) && c.TouchedAt < limit, stop)).DeletedCount;
            }
        }
        return (versions, chunks);
    }

    /// <summary>The chunks count as used until now, so they stay for another day.</summary>
    public async Task<bool> RemoveVersion(Guid id, DateTime? onlyIfUntouchedSince, CancellationToken stop)
    {
        if (await db.Versions.Find(v => v.Id == id).FirstOrDefaultAsync(stop) is not { } version) return false;
        await Touch(version.GroupId, version.Files.SelectMany(f => f.Chunks), stop);
        var limit = onlyIfUntouchedSince ?? DateTime.MaxValue;
        return (await db.Versions.DeleteOneAsync(v => v.Id == id && v.TouchedAt < limit, stop)).DeletedCount > 0;
    }
}

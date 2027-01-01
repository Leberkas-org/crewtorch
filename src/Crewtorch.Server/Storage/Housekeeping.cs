using Crewtorch.Core;
using Crewtorch.Server.Data;
using Crewtorch.Server.Worlds;
using MongoDB.Driver;

namespace Crewtorch.Server.Storage;

/// <summary>Removes what is no longer needed, shortly after a start and then every few hours.</summary>
sealed class Housekeeping(Database db, WorldGateway worlds, ChunkStore chunks, TimeProvider clock, ILogger<Housekeeping> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await Task.Delay(TimeSpan.FromMinutes(10), clock, stop);
        using var timer = new PeriodicTimer(TimeSpan.FromHours(6), clock);
        do
        {
            try
            {
                await Run(stop);
            }
            catch (Exception e) when (e is MongoException or TimeoutException or ProblemException)
            {
                log.LogWarning(e, "Housekeeping did not finish. It runs again later.");
            }
        }
        while (await timer.WaitForNextTickAsync(stop));
    }

    public async Task Run(CancellationToken stop)
    {
        foreach (var world in await db.Worlds.Find(_ => true).Project(w => w.Id).ToListAsync(stop)) await worlds.Ask(new ApplyRetention(world));
        var members = await db.MembersOfAnyCrew(stop);
        await db.Pictures.DeleteManyAsync(p => !members.Contains(p.SteamId), stop);
        var (versions, removed) = await chunks.CleanUp(stop);
        if (versions + removed > 0) log.LogInformation("Removed {Versions} unfinished versions and {Chunks} unused chunks.", versions, removed);
    }
}

/// <summary>The command <c>check-data</c>: reads everything and names every version that cannot be restored exactly.</summary>
sealed class DataCheck(Database db, ChunkStore chunks)
{
    public async Task<bool> Run(TextWriter output, CancellationToken stop)
    {
        var (good, bad) = (0, 0);
        foreach (var world in await db.Worlds.Find(_ => true).ToListAsync(stop))
        {
            foreach (var entry in world.Versions)
            {
                if (await FindProblem(world, entry, stop) is { } problem)
                {
                    bad++;
                    await output.WriteLineAsync($"World \"{world.Name}\", version {entry.Id} from {entry.CreatedAt:u}: {problem}");
                }
                else good++;
            }
        }
        await output.WriteLineAsync($"{good} versions are complete, {bad} are not.");
        return bad == 0;
    }

    async Task<string?> FindProblem(WorldDoc world, VersionEntry entry, CancellationToken stop)
    {
        if (await db.Versions.Find(v => v.Id == entry.Id).FirstOrDefaultAsync(stop) is not { Files.Count: > 0 } version) return "the file list is missing";
        foreach (var file in version.Files)
            if (await chunks.Problem(world.GroupId, new SaveFile(file.Path, file.Size, file.Sha256, [.. file.Chunks]), stop) is { } problem)
                return $"{file.Path}: {problem}";
        return null;
    }
}

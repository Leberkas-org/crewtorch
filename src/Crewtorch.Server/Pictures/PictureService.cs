using System.Security.Cryptography;
using System.Threading.Channels;
using Crewtorch.Core;
using Crewtorch.Server.Data;
using Crewtorch.Server.Live;
using MongoDB.Driver;

namespace Crewtorch.Server.Pictures;

/// <summary>
/// Looks for the pictures of everybody who is in a crew, one after another. Nothing ever waits for it, and when it fails
/// the apps show a letter.
/// </summary>
sealed class PictureService(Database db, IServiceScopeFactory scopes, LiveUpdates live, TimeProvider clock, ILogger<PictureService> log) : BackgroundService
{
    static readonly TimeSpan LookEvery = TimeSpan.FromDays(1), Rounds = TimeSpan.FromHours(1), Pause = TimeSpan.FromMilliseconds(500);

    /// <summary>Without a player it is time for a round. What does not fit is found by the next round.</summary>
    readonly Channel<(SteamId? Player, bool Always)> wanted =
        Channel.CreateBounded<(SteamId?, bool)>(new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropWrite });
    DateTimeOffset pausedUntil;

    /// <param name="always">Even when the last look was less than a day ago.</param>
    public void LookSoon(SteamId player, bool always = false) => wanted.Writer.TryWrite((player, always));

    protected override Task ExecuteAsync(CancellationToken stop) => Task.WhenAll(Work(stop), StartRounds(stop));

    async Task StartRounds(CancellationToken stop)
    {
        await Task.Delay(TimeSpan.FromMinutes(1), clock, stop);
        using var timer = new PeriodicTimer(Rounds, clock);
        do wanted.Writer.TryWrite((null, false));
        while (await timer.WaitForNextTickAsync(stop));
    }

    async Task Work(CancellationToken stop)
    {
        await foreach (var (player, always) in wanted.Reader.ReadAllAsync(stop))
        {
            try
            {
                if (player is { } one) await LookAt(one, always, stop);
                else foreach (var member in await Due(stop)) await LookAt(member, false, stop);
            }
            // An unexpected error here would end the whole server.
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                log.LogWarning(e, "Could not look for a picture. It is tried again later.");
            }
        }
    }

    async Task<List<SteamId>> Due(CancellationToken stop)
    {
        var members = await db.MembersOfAnyCrew(stop);
        var since = (clock.GetUtcNow() - LookEvery).UtcDateTime;
        var fresh = await db.Pictures.Find(p => p.LookedAt > since).Project(p => p.SteamId).ToListAsync(stop);
        return [.. members.Except(fresh).Select(Wire.SteamId)];
    }

    async Task LookAt(SteamId player, bool always, CancellationToken stop)
    {
        var (id, now) = (player.Text(), clock.GetUtcNow());
        if (now < pausedUntil || !await db.Groups.Find(g => g.Members.Any(m => m.SteamId == id)).AnyAsync(stop)) return;
        var since = (now - LookEvery).UtcDateTime;
        if (!always && await db.Pictures.Find(p => p.SteamId == id && p.LookedAt > since).AnyAsync(stop)) return;

        // A new client every time, because this service lives as long as the server.
        await using var scope = scopes.CreateAsyncScope();
        var (look, image) = await scope.ServiceProvider.GetRequiredService<SteamPictures>().Find(player, stop);
        if (look == Look.Refused)
        {
            pausedUntil = now + Rounds;
            log.LogInformation("Steam wants fewer requests. Pictures are looked up again in an hour.");
            return;
        }

        // The time counts even after a failure, so that Steam is not asked again and again.
        var change = Builders<PictureDoc>.Update.Set(p => p.LookedAt, now.UtcDateTime);
        var hash = image is null ? null : Convert.ToHexStringLower(SHA256.HashData(image));
        if (look != Look.Failed) change = change.Set(p => p.Hash, hash).Set(p => p.Data, image);
        var before = await db.Pictures.FindOneAndUpdateAsync<PictureDoc>(p => p.SteamId == id, change,
            new() { IsUpsert = true, ReturnDocument = ReturnDocument.Before }, stop);
        if (look != Look.Failed && before?.Hash != hash) live.PlayerChanged(player);
        // In real time: it is about being polite to Steam.
        await Task.Delay(Pause, stop);
    }
}

static class PictureRoutes
{
    public static void Map(IEndpointRouteBuilder signedIn) =>
        signedIn.MapGet("/pictures/{hash}", async (string hash, Database db, HttpResponse response, CancellationToken stop) =>
        {
            var image = Wire.IsHash(hash) ? await db.Pictures.Find(p => p.Hash == hash).Project(p => p.Data).FirstOrDefaultAsync(stop) : null;
            if (image is null) throw ProblemException.NotFound();
            response.Headers.CacheControl = "private, max-age=31536000, immutable";
            return Results.Bytes(image, SteamPictures.TypeOf(image));
        });
}

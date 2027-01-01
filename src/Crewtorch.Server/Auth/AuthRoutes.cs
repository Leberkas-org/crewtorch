using System.Collections.Immutable;
using System.Threading.RateLimiting;
using Crewtorch.Core;
using Crewtorch.Protocol;
using Crewtorch.Server.Data;
using Crewtorch.Server.Live;
using Crewtorch.Server.Pictures;
using Microsoft.AspNetCore.RateLimiting;
using MongoDB.Driver;

namespace Crewtorch.Server.Auth;

static class AuthRoutes
{
    public const string RateLimit = "sign-in";
    public const int AttemptsPerMinute = 30;

    static readonly TimeSpan SignInTime = TimeSpan.FromMinutes(10), CodeTime = TimeSpan.FromSeconds(60);

    public static void AddLimits(RateLimiterOptions options)
    {
        options.AddPolicy(RateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = AttemptsPerMinute, Window = TimeSpan.FromMinutes(1) }));
        options.OnRejected = async (context, _) => await ProblemResults.Write(context.HttpContext,
            new("Too many attempts. Wait a minute.", 429, Codes.TooManyRequests));
    }

    public static void Map(IEndpointRouteBuilder open, IEndpointRouteBuilder signedIn)
    {
        var auth = open.MapGroup("/auth").RequireRateLimiting(RateLimit);
        auth.MapGet("/start", Start).WithMetadata(new OpenedInBrowser());
        auth.MapGet("/callback", Callback).WithMetadata(new OpenedInBrowser());
        auth.MapPost("/token", Exchange);

        signedIn.MapGet("/me", GetMe);
        signedIn.MapPut("/me", async (SetDisplayName body, Caller caller, Database db, ServerSettings settings, LiveUpdates live) =>
        {
            if (settings.SteamApiKey is not null) throw ProblemException.Invalid("This server uses the names from Steam.");
            await SaveName(db, caller.Player, Wire.Name(body.DisplayName, 32));
            live.PlayerChanged(caller.Player);
            return await GetMe(caller, db, settings);
        });
        signedIn.MapGet("/devices", async (Caller caller, Database db) =>
            (await db.Devices.Find(d => d.SteamId == caller.Player.Text()).SortByDescending(d => d.LastUsedAt).ToListAsync())
            .Select(d => new Device(d.Id, d.Name, d.CreatedAt, d.LastUsedAt, d.Id == caller.Device)).ToImmutableList());
        signedIn.MapDelete("/devices/{id:guid}", async (Guid id, Caller caller, Database db, LiveUpdates live) =>
        {
            var gone = await db.Devices.DeleteOneAsync(d => d.Id == id && d.SteamId == caller.Player.Text());
            if (gone.DeletedCount == 0) throw ProblemException.NotFound();
            live.DeviceRevoked(id);
            return Results.NoContent();
        });
    }

    static async Task<IResult> Start(string challenge, int port, Database db, SteamClient steam, TimeProvider clock)
    {
        if (!Wire.IsHash(challenge) || port is < 1024 or > 65535) throw ProblemException.Invalid("The sign-in link is not valid.");
        var state = Secrets.New();
        await db.Logins.InsertOneAsync(new()
        {
            Id = Secrets.Hash("state:" + state),
            Challenge = challenge,
            Port = port,
            ExpiresAt = (clock.GetUtcNow() + SignInTime).UtcDateTime,
        });
        return Results.Redirect(steam.SignInUrl(state));
    }

    static async Task<IResult> Callback(string state, HttpRequest request, Database db, SteamClient steam, PictureService pictures, TimeProvider clock, CancellationToken stop)
    {
        // Taking the entry out makes sure that every answer works only once.
        if (await Take(db, "state:" + state, clock) is not { } login || await steam.Verify(request.Query, state, stop) is not { } player)
            throw new ProblemException(400, Codes.SignInFailed, "Signing in did not work. Start again in the app.");

        if (await steam.FindName(player, stop) is { } name) await SaveName(db, player, name);
        pictures.LookSoon(player, always: true);
        var code = Secrets.New();
        await db.Logins.InsertOneAsync(new()
        {
            Id = Secrets.Hash("code:" + code),
            Challenge = login.Challenge,
            Port = login.Port,
            SteamId = player.Text(),
            ExpiresAt = (clock.GetUtcNow() + CodeTime).UtcDateTime,
        }, cancellationToken: stop);
        return Results.Redirect($"http://127.0.0.1:{login.Port}/?code={code}");
    }

    static async Task<SignedIn> Exchange(ExchangeCode body, Database db, TimeProvider clock)
    {
        if (await Take(db, "code:" + body.Code, clock) is not { SteamId: { } steamId } login || Secrets.Hash(body.Secret) != login.Challenge)
            throw new ProblemException(400, Codes.SignInFailed, "Signing in did not work. Start again in the app.");

        var token = Secrets.New();
        var now = clock.GetUtcNow().UtcDateTime;
        await db.Users.UpdateOneAsync(u => u.SteamId == steamId,
            Builders<UserDoc>.Update.SetOnInsert(u => u.SteamId, steamId), new UpdateOptions { IsUpsert = true });
        await db.Devices.InsertOneAsync(new()
        {
            Id = Guid.CreateVersion7(),
            SteamId = steamId,
            TokenHash = Secrets.Hash(token),
            Name = Wire.Name(body.DeviceName),
            CreatedAt = now,
            LastUsedAt = now,
        });
        return new(token, steamId, (await db.Users.Find(u => u.SteamId == steamId).FirstOrDefaultAsync())?.DisplayName);
    }

    static async Task<Me> GetMe(Caller caller, Database db, ServerSettings settings)
    {
        var user = await db.Users.Find(u => u.SteamId == caller.Player.Text()).FirstOrDefaultAsync();
        return new(caller.Player.Text(), settings.ServerAdmins.Contains(caller.Player), user?.DisplayName, settings.CanCreateGroups(caller.Player));
    }

    static async Task<LoginDoc?> Take(Database db, string secret, TimeProvider clock)
    {
        var login = await db.Logins.FindOneAndDeleteAsync(l => l.Id == Secrets.Hash(secret));
        return login is not null && login.ExpiresAt > clock.GetUtcNow().UtcDateTime ? login : null;
    }

    static Task SaveName(Database db, SteamId player, string name) =>
        db.Users.UpdateOneAsync(u => u.SteamId == player.Text(),
            Builders<UserDoc>.Update.Set(u => u.DisplayName, name), new UpdateOptions { IsUpsert = true });
}

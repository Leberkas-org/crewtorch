using System.Security.Claims;
using System.Text.Encodings.Web;
using Crewtorch.Core;
using Crewtorch.Protocol;
using Crewtorch.Server.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using MongoDB.Driver;

namespace Crewtorch.Server.Auth;

/// <summary>The signed-in player and the device the request came from.</summary>
sealed record Caller(SteamId Player, Guid Device)
{
    public static ValueTask<Caller> BindAsync(HttpContext context) => ValueTask.FromResult(new Caller(
        Wire.SteamId(context.User.FindFirstValue(ClaimTypes.NameIdentifier)!), Guid.Parse(context.User.FindFirstValue("device")!)));
}

sealed class DeviceAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory log, UrlEncoder encoder, Database db, TimeProvider clock)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, log, encoder)
{
    public const string Name = "Device";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        const string prefix = "Bearer ";
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith(prefix, StringComparison.Ordinal)) return AuthenticateResult.NoResult();

        var hash = Secrets.Hash(header[prefix.Length..]);
        if (await db.Devices.Find(d => d.TokenHash == hash).FirstOrDefaultAsync(Context.RequestAborted) is not { } device)
            return AuthenticateResult.Fail("Unknown device.");

        var now = clock.GetUtcNow().UtcDateTime;
        if (now - device.LastUsedAt > TimeSpan.FromHours(1))
            await db.Devices.UpdateOneAsync(d => d.Id == device.Id, Builders<DeviceDoc>.Update.Set(d => d.LastUsedAt, now));

        var identity = new ClaimsIdentity(
            [new(ClaimTypes.NameIdentifier, device.SteamId), new("device", device.Id.ToString())], Name);
        return AuthenticateResult.Success(new(new(identity), Name));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties) =>
        new Problem("Sign in first.", 401, Codes.SignInFailed).ToResult().ExecuteAsync(Context);
}

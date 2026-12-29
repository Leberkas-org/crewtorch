using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;

const string Steam = "https://steamcommunity.com/openid/login";
const string Ns = "http://specs.openid.net/auth/2.0";
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpClient();
var app = builder.Build();
var publicUrl = (app.Configuration["PUBLIC_URL"] ?? "http://localhost:5199").TrimEnd('/');
var logins = new ConcurrentDictionary<string, Login>();
var codes = new ConcurrentDictionary<string, Code>();
app.UseWebSockets();

app.Map("/ws", async context =>
{
    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    var buffer = new byte[1024];
    var message = await socket.ReceiveAsync(buffer, context.RequestAborted);
    await socket.SendAsync(buffer.AsMemory(0, message.Count), message.MessageType, true, context.RequestAborted);
});

app.MapGet("/auth/start", (string challenge, int port) =>
{
    var state = Token();
    logins[state] = new(challenge, port, DateTimeOffset.UtcNow.AddMinutes(10));
    return Results.Redirect(QueryHelpers.AddQueryString(Steam, new Dictionary<string, string?>
    {
        ["openid.ns"] = Ns,
        ["openid.mode"] = "checkid_setup",
        ["openid.return_to"] = ReturnTo(state),
        ["openid.realm"] = publicUrl,
        ["openid.identity"] = Ns + "/identifier_select",
        ["openid.claimed_id"] = Ns + "/identifier_select",
    }));
});

app.MapGet("/auth/callback", async (string state, HttpRequest request, IHttpClientFactory http, ILogger<Program> log) =>
{
    if (!logins.TryRemove(state, out var login) || login.Expires < DateTimeOffset.UtcNow) return Results.BadRequest("unknown or used state");
    var answer = request.Query.Where(p => p.Key.StartsWith("openid.")).ToDictionary(p => p.Key, p => p.Value.ToString());
    if (await Verify(answer, state, http) is not { } steamId) return Results.BadRequest("Steam did not confirm this sign-in");

    // Spike only: the same answer must not work twice, and a changed one must not work at all.
    log.LogInformation("reused answer rejected: {Ok}", await Verify(answer, state, http) is null);
    var changed = new Dictionary<string, string>(answer);
    changed["openid.claimed_id"] = changed["openid.identity"] = "https://steamcommunity.com/openid/id/76561197960265729";
    log.LogInformation("changed answer rejected: {Ok}", await Verify(changed, state, http) is null);

    var code = Token();
    codes[code] = new(steamId, login.Challenge, DateTimeOffset.UtcNow.AddSeconds(60));
    return Results.Redirect($"http://127.0.0.1:{login.Port}/?code={code}");
});

app.MapPost("/auth/token", (Exchange body) =>
    codes.TryRemove(body.Code, out var code) && code.Expires > DateTimeOffset.UtcNow
    && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(body.Secret)), Encoding.ASCII.GetBytes(code.Challenge))
        ? Results.Ok(new { steamId = code.SteamId, token = Token() })
        : Results.Unauthorized());

app.Run();

string ReturnTo(string state) => $"{publicUrl}/auth/callback?state={state}";
static string Token() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(secret)));

async Task<string?> Verify(Dictionary<string, string> answer, string state, IHttpClientFactory http)
{
    string Get(string key) => answer.GetValueOrDefault("openid." + key, "");
    var signed = Get("signed").Split(',');
    var id = Regex.Match(Get("claimed_id"), @"\Ahttps://steamcommunity\.com/openid/id/(7656119[0-9]{10})\z");
    if (Get("ns") != Ns || Get("mode") != "id_res" || Get("op_endpoint") != Steam || Get("return_to") != ReturnTo(state)
        || !id.Success || Get("identity") != Get("claimed_id")
        || !new[] { "op_endpoint", "claimed_id", "identity", "return_to", "response_nonce", "assoc_handle" }.All(signed.Contains))
        return null;
    var check = new Dictionary<string, string>(answer) { ["openid.mode"] = "check_authentication" };
    using var response = await http.CreateClient().PostAsync(Steam, new FormUrlEncodedContent(check));
    var lines = (await response.Content.ReadAsStringAsync()).Split('\n');
    return response.IsSuccessStatusCode && lines.Contains("is_valid:true") ? id.Groups[1].Value : null;
}

record Login(string Challenge, int Port, DateTimeOffset Expires);
record Code(string SteamId, string Challenge, DateTimeOffset Expires);
record Exchange(string Code, string Secret);

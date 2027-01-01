using System.Text.Json.Serialization;
using Akka.Actor;
using Akka.Hosting;
using Crewtorch.Protocol;
using Crewtorch.Server;
using Crewtorch.Server.Auth;
using Crewtorch.Server.Data;
using Crewtorch.Server.Groups;
using Crewtorch.Server.Live;
using Crewtorch.Server.Pictures;
using Crewtorch.Server.Storage;
using Crewtorch.Server.Worlds;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.HttpOverrides;
using MongoDB.Driver;

var builder = WebApplication.CreateBuilder(args);
ServerSettings settings;
try
{
    settings = ServerSettings.Read(builder.Configuration);
}
catch (InvalidSettingException e)
{
    await Console.Error.WriteLineAsync($"Crewtorch cannot start: {e.Message}");
    return 2;
}

var services = builder.Services;
services.AddSingleton(settings);
services.AddSingleton<Pages>();
services.AddSingleton(TimeProvider.System);
services.AddSingleton<Database>();
services.AddSingleton<ChunkStore>();
services.AddSingleton<IWorldStore, WorldStore>();
services.AddSingleton<Presence>();
services.AddSingleton<Views>();
services.AddSingleton<LiveUpdates>();
services.AddSingleton<WorldGateway>();
services.AddSingleton<GroupAccess>();
services.AddSingleton<DataCheck>();
services.AddSingleton<Housekeeping>();
services.AddHostedService(p => p.GetRequiredService<Housekeeping>());
services.AddSingleton<PictureService>();
services.AddHostedService(p => p.GetRequiredService<PictureService>());
services.AddHostedService<LiveClock>();
services.AddHttpClient<SteamClient>(http => http.Timeout = TimeSpan.FromSeconds(15));
services.AddHttpClient<SteamPictures>(http => http.Timeout = TimeSpan.FromSeconds(15))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
services.AddAuthentication(DeviceAuthentication.Name).AddScheme<AuthenticationSchemeOptions, DeviceAuthentication>(DeviceAuthentication.Name, null);
services.AddAuthorization();
services.AddRateLimiter(AuthRoutes.AddLimits);
services.ConfigureHttpJsonOptions(options =>
{
    // The same rules as in ProtocolJson.
    var json = options.SerializerOptions;
    json.TypeInfoResolverChain.Insert(0, ProtocolJson.Default);
    json.Converters.Add(new JsonStringEnumConverter());
    json.RespectNullableAnnotations = true;
    json.RespectRequiredConstructorParameters = true;
});
services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
    foreach (var proxy in settings.TrustedProxies) options.KnownIPNetworks.Add(proxy);
});
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;
    kestrel.Limits.MaxRequestBodySize = Wire.ChunkSize + 64 * 1024;
});
services.AddAkka("crewtorch", (akka, provider) => akka
    .ConfigureLoggers(log => log.ClearLoggers().AddLoggerFactory())
    .WithActors((system, registry) =>
    {
        var clock = provider.GetRequiredService<TimeProvider>();
        var presence = provider.GetRequiredService<Presence>();
        registry.Register<LiveActor>(system.ActorOf(Props.Create(() => new LiveActor(
            provider.GetRequiredService<Database>(), provider.GetRequiredService<Views>(), presence, clock,
            provider.GetRequiredService<ILogger<LiveActor>>())), "live"));
        registry.Register<WorldsActor>(system.ActorOf(Props.Create(() => new WorldsActor(id => Props.Create(() => new WorldActor(
            id, provider.GetRequiredService<IWorldStore>(), provider.GetRequiredService<LiveUpdates>(), presence, clock, settings.Retention,
            provider.GetRequiredService<ILogger<WorldActor>>())))), "worlds"));
    }));

var app = builder.Build();
if (args is ["check-data", ..]) return await app.Services.GetRequiredService<DataCheck>().Run(Console.Out, default) ? 0 : 1;

await app.Services.GetRequiredService<Database>().CreateIndexes(default);
var errors = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Crewtorch.Server.Requests");
app.UseForwardedHeaders();
var hasWarned = 0;
app.Use((context, next) =>
{
    // The header is still there and nothing was taken from it, so the proxy is not trusted.
    if (context.Request.Headers.ContainsKey("X-Forwarded-For") && !context.Request.Headers.ContainsKey("X-Original-For")
        && Interlocked.Exchange(ref hasWarned, 1) == 0)
        errors.LogWarning("Requests come through a proxy at {Address} that is not listed in CREWTORCH_TRUSTED_PROXIES. "
            + "All players share one limit for sign-in attempts until it is.", context.Connection.RemoteIpAddress);
    return next(context);
});
app.Use((context, next) => ProblemResults.Handle(context, next, errors));
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseWebSockets();

app.MapGet("/health", async (Database db, CancellationToken stop) =>
{
    try
    {
        return Results.Ok(new { status = "ok", chunks = await db.CountChunks(stop) });
    }
    catch (Exception e) when (e is MongoException or TimeoutException)
    {
        return Results.Json(new { status = "database does not answer" }, statusCode: 503);
    }
});
app.Services.GetRequiredService<Pages>().Map(app);

var open = app.MapGroup("/v1");
var signedIn = app.MapGroup("/v1").RequireAuthorization();
open.MapGet("/server", () => new ServerInfo(typeof(ServerSettings).Assembly.GetName().Version!.ToString(3), settings.MinimumAppVersion.ToString()));
AuthRoutes.Map(open, signedIn);
GroupRoutes.Map(signedIn);
WorldRoutes.Map(signedIn);
PictureRoutes.Map(signedIn);
signedIn.Map("/live", LiveSocket.Handle);

await app.RunAsync();
return 0;

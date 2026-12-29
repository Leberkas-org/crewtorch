using Crewtorch.Core;
using Crewtorch.Protocol;
using Crewtorch.Server.Auth;
using Crewtorch.Server.Data;
using Crewtorch.Server.Groups;
using Crewtorch.Server.Live;
using Crewtorch.Server.Storage;
using MongoDB.Driver;

namespace Crewtorch.Server.Worlds;

static class WorldRoutes
{
    public const string AppVersionHeader = "X-Crewtorch-Version";

    public static void Map(IEndpointRouteBuilder signedIn)
    {
        var chunks = signedIn.MapGroup("/groups/{group:guid}/chunks");
        chunks.MapPost("/missing", async (Guid group, FindMissingChunks body, Caller caller, GroupAccess access, ChunkStore store, CancellationToken stop) =>
        {
            await access.Member(group, caller);
            if (body.Hashes.Count > 5000 || !body.Hashes.All(Wire.IsHash)) throw ProblemException.Invalid("The list of hashes is not valid.");
            return new MissingChunks(await store.FindMissing(group, body.Hashes, stop));
        });
        chunks.MapPut("/{hash}", async (Guid group, string hash, HttpRequest request, Caller caller, GroupAccess access, ChunkStore store, ServerSettings settings, CancellationToken stop) =>
        {
            await access.Member(group, caller);
            if (!Wire.IsHash(hash)) throw ProblemException.Invalid("Not a SHA-256 hash.");
            // Unfinished uploads count too, so without this check they could fill the disk.
            if (await store.UsedBytes(group, stop) >= settings.GroupHardLimitBytes) throw WorldActor.GroupFull();
            await store.Put(group, hash, await ReadChunk(request, stop), stop);
            return Results.NoContent();
        });
        chunks.MapGet("/{hash}", async (Guid group, string hash, Caller caller, GroupAccess access, ChunkStore store, CancellationToken stop) =>
        {
            await access.Member(group, caller);
            return Results.Bytes(await store.Get(group, hash, stop) ?? throw ProblemException.NotFound());
        });

        var worlds = signedIn.MapGroup("/groups/{group:guid}/worlds");
        worlds.MapGet("/", async (Guid group, Caller caller, GroupAccess access, Views views, CancellationToken stop) =>
        {
            await access.Member(group, caller);
            return await views.WorldsOf([group], stop);
        });
        worlds.MapPost("/", async (Guid group, AddWorld body, Caller caller, WorldGateway gateway, Views views, ServerSettings settings) =>
            await views.World((WorldDoc)await gateway.Ask(new AddTheWorld(Wire.Id(body.WorldId), group, caller, Wire.Request(body.RequestId),
                Wire.Name(body.Name), Wire.Name(body.Game), Wire.NewVersion(body.Version, settings.MaxVersionBytes, isFirst: true))), default));

        var world = worlds.MapGroup("/{world:guid}");
        // The world checks this again when it is the request's turn. This only keeps strangers from starting its actor.
        world.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            await http.RequestServices.GetRequiredService<GroupAccess>().Member(Guid.Parse((string)http.GetRouteValue("group")!), await Caller.BindAsync(http));
            return await next(context);
        });
        world.MapPut("/", async (Guid group, Guid world, RenameWorld body, Caller caller, WorldGateway gateway, Views views) =>
            await views.World((WorldDoc)await gateway.Ask(new RenameTheWorld(world, group, caller, Wire.Name(body.Name))), default));
        world.MapDelete("/", async (Guid group, Guid world, Caller caller, WorldGateway gateway) =>
        {
            await gateway.Ask(new DeleteTheWorld(world, group, caller));
            return Results.NoContent();
        });
        world.MapGet("/versions", async (Guid group, Guid world, Caller caller, GroupAccess access, Database db, Views views, CancellationToken stop) =>
        {
            await access.Member(group, caller);
            var doc = await db.Worlds.Find(w => w.Id == world && w.GroupId == group).FirstOrDefaultAsync(stop);
            return await views.Versions(doc ?? throw ProblemException.NotFound(), stop);
        });

        world.MapPost("/host", (Guid group, Guid world, TakeHostingRequest r, HttpRequest http, Caller by, WorldGateway gateway, ServerSettings settings) =>
        {
            RequireAppVersion(http, settings);
            var (request, session) = (Wire.Request(r.RequestId), Wire.Session(r.NewSessionId));
            return gateway.Run(group, world, by, _ => new TakeHosting(request, by.Player, session));
        });
        world.MapPost("/take-over", (Guid group, Guid world, TakeOverRequest r, HttpRequest http, Caller by, WorldGateway gateway, ServerSettings settings) =>
        {
            RequireAppVersion(http, settings);
            var (request, expected, session) = (Wire.Request(r.RequestId), Wire.Session(r.ExpectedSessionId), Wire.Session(r.NewSessionId));
            return gateway.Run(group, world, by, f => new TakeOver(request, by.Player, expected, session, f.Activity, f.IsAdmin));
        });
        world.MapPost("/end-session", (Guid group, Guid world, EndSessionRequest r, Caller by, WorldGateway gateway) =>
        {
            var (request, session) = (Wire.Request(r.RequestId), Wire.Session(r.SessionId));
            return gateway.Run(group, world, by, f => new EndSession(request, by.Player, session, f.IsAdmin));
        });
        world.MapPost("/hand-back", (Guid group, Guid world, HandBackRequest r, Caller by, WorldGateway gateway) =>
        {
            var (request, session, last) = (Wire.Request(r.RequestId), Wire.Session(r.SessionId), Wire.Version(r.LastVersionId));
            return gateway.Run(group, world, by, _ => new HandBack(request, by.Player, session, last));
        });
        world.MapPost("/runs", (Guid group, Guid world, CommitRunRequest r, Caller by, WorldGateway gateway, ServerSettings settings) =>
        {
            var (request, session, version) = (Wire.Request(r.RequestId), Wire.Session(r.SessionId), Wire.NewVersion(r.Version, settings.MaxVersionBytes));
            return gateway.Run(group, world, by, _ => new CommitRun(request, by.Player, session, version));
        });
        world.MapPost("/side-copies", (Guid group, Guid world, CommitSideCopyRequest r, Caller by, WorldGateway gateway, ServerSettings settings) =>
        {
            var (request, version) = (Wire.Request(r.RequestId), Wire.NewVersion(r.Version, settings.MaxVersionBytes));
            return gateway.Run(group, world, by, _ => new CommitSideCopy(request, by.Player, version));
        });
        world.MapPost("/versions/{version:guid}/push", (Guid group, Guid world, Guid version, PushSideCopyRequest r, Caller by, WorldGateway gateway) =>
        {
            var (request, copy, head) = (Wire.Request(r.RequestId), Wire.Version(version), Wire.Version(r.ExpectedHeadId));
            return gateway.Run(group, world, by, _ => new PushSideCopy(request, by.Player, copy, head));
        });
        world.MapPost("/versions/{version:guid}/restore", (Guid group, Guid world, Guid version, RestoreRequest r, Caller by, WorldGateway gateway) =>
        {
            var (request, old, head, id) = (Wire.Request(r.RequestId), Wire.Version(version), Wire.Version(r.ExpectedHeadId), Wire.Version(r.NewVersionId));
            return gateway.Run(group, world, by, _ => new Restore(request, by.Player, old, head, id));
        });
        world.MapPost("/versions/{version:guid}/pin", (Guid group, Guid world, Guid version, SetPinnedRequest r, Caller by, WorldGateway gateway) =>
        {
            var (request, id) = (Wire.Request(r.RequestId), Wire.Version(version));
            return gateway.Run(group, world, by, _ => new SetPinned(request, by.Player, id, r.Pinned));
        });
        world.MapPost("/versions/{version:guid}/delete", (Guid group, Guid world, Guid version, DeleteVersionRequest r, Caller by, WorldGateway gateway) =>
        {
            var (request, id) = (Wire.Request(r.RequestId), Wire.Version(version));
            return gateway.Run(group, world, by, f => new DeleteVersion(request, by.Player, id, f.IsAdmin));
        });
    }

    /// <summary>Only for starting. An older app can always finish what it began.</summary>
    static void RequireAppVersion(HttpRequest request, ServerSettings settings)
    {
        if (!System.Version.TryParse(request.Headers[AppVersionHeader], out var version) || version < settings.MinimumAppVersion)
            throw new ProblemException(426, Codes.AppTooOld, $"This server needs at least version {settings.MinimumAppVersion} of the app.");
    }

    static async Task<byte[]> ReadChunk(HttpRequest request, CancellationToken stop)
    {
        if (request.ContentLength > Wire.ChunkSize) throw TooLarge();
        var buffer = new byte[Math.Min(request.ContentLength ?? Wire.ChunkSize, Wire.ChunkSize) + 1];
        var length = await request.Body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, stop);
        if (length > Wire.ChunkSize) throw TooLarge();
        return length > 0 ? buffer[..length] : throw ProblemException.Invalid("The body is empty.");

        static ProblemException TooLarge() => new(413, Codes.InvalidRequest, "A chunk has at most 4 MB.");
    }
}

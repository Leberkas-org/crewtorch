using Crewtorch.Core;
using Crewtorch.Protocol;
using Crewtorch.Server.Auth;
using Crewtorch.Server.Data;
using Crewtorch.Server.Live;
using Crewtorch.Server.Pictures;
using Crewtorch.Server.Worlds;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Crewtorch.Server.Groups;

sealed class GroupAccess(Database db)
{
    /// <summary>A stranger gets the same answer as for a group that does not exist.</summary>
    public async Task<GroupDoc> Member(Guid id, Caller caller) =>
        await db.Groups.Find(g => g.Id == id && g.Members.Any(m => m.SteamId == caller.Player.Text())).FirstOrDefaultAsync()
        ?? throw ProblemException.NotFound();

    public async Task<GroupDoc> Admin(Guid id, Caller caller)
    {
        var group = await Member(id, caller);
        return group.Find(caller.Player)!.IsAdmin ? group : throw ProblemException.NotAdmin();
    }
}

/// <summary>A group is one document, so conditional updates are enough to keep it correct.</summary>
static class GroupRoutes
{
    public static readonly TimeSpan InviteTime = TimeSpan.FromDays(7);

    public static void Map(IEndpointRouteBuilder signedIn)
    {
        var groups = signedIn.MapGroup("/groups");
        groups.MapGet("/", (Caller caller, Views views, CancellationToken stop) => views.GroupsOf(caller.Player, stop));
        groups.MapPost("/", async (CreateGroup body, Caller caller, Database db, Views views, LiveUpdates live, PictureService pictures, ServerSettings settings) =>
        {
            if (!settings.CanCreateGroups(caller.Player)) throw ProblemException.NotAdmin();
            var group = new GroupDoc
            {
                Id = Guid.CreateVersion7(),
                Name = Wire.Name(body.Name),
                Members = [new() { SteamId = caller.Player.Text(), IsAdmin = true }],
            };
            await db.Groups.InsertOneAsync(group);
            live.MemberAdded(group.Id, caller.Player);
            pictures.LookSoon(caller.Player);
            return await views.Group(group, default);
        });

        var one = groups.MapGroup("/{group:guid}");
        one.MapPut("/", async (Guid group, CreateGroup body, Caller caller, GroupAccess access, Database db, Views views, LiveUpdates live) =>
        {
            await access.Admin(group, caller);
            await db.Groups.UpdateOneAsync(g => g.Id == group, Builders<GroupDoc>.Update.Set(g => g.Name, Wire.Name(body.Name)));
            live.GroupChanged(group);
            return await views.Group(await access.Member(group, caller), default);
        });
        one.MapPost("/members", async (Guid group, AddMember body, Caller caller, GroupAccess access, Database db, Views views, LiveUpdates live, PictureService pictures) =>
        {
            await access.Admin(group, caller);
            await Add(db, live, pictures, group, Wire.SteamId(body.SteamId));
            return await views.Group(await access.Member(group, caller), default);
        });
        one.MapPut("/members/{player}", async (Guid group, string player, SetRole body, Caller caller, GroupAccess access, Database db, Views views, LiveUpdates live) =>
        {
            await access.Admin(group, caller);
            await ChangeMember(db, group, Wire.SteamId(player), needsOtherAdmin: !body.IsAdmin,
                Builders<GroupDoc>.Update.Set("Members.$[m].IsAdmin", body.IsAdmin),
                new() { ArrayFilters = [new BsonDocumentArrayFilterDefinition<BsonDocument>(new("m.SteamId", player))] });
            live.GroupChanged(group);
            return await views.Group(await access.Member(group, caller), default);
        });
        one.MapDelete("/members/{player}", async (Guid group, string player, Caller caller, GroupAccess access, Database db, WorldGateway worlds, LiveUpdates live) =>
        {
            var gone = Wire.SteamId(player);
            if (gone == caller.Player) await access.Member(group, caller);
            else await access.Admin(group, caller);
            if (await db.Groups.Find(g => g.Id == group && g.Members.Any(m => m.SteamId == player)).AnyAsync())
                await ChangeMember(db, group, gone, needsOtherAdmin: true, Builders<GroupDoc>.Update.PullFilter(g => g.Members, m => m.SteamId == player));

            // From here on everything can be repeated, in case the server stops in between.
            live.MemberRemoved(group, gone);
            // Whoever is removed may know links that were not used yet.
            await db.Invites.DeleteManyAsync(i => i.GroupId == group);
            // Every world is asked, because one could be starting a session for this player right now.
            foreach (var world in await db.Worlds.Find(w => w.GroupId == group).Project(w => w.Id).ToListAsync())
                await worlds.Ask(new EndForRemovedMember(world, gone, caller.Player));
            return Results.NoContent();
        });

        one.MapPost("/invites", async (Guid group, Caller caller, GroupAccess access, Database db, ServerSettings settings, TimeProvider clock) =>
        {
            await access.Admin(group, caller);
            var code = Secrets.New();
            var expires = clock.GetUtcNow() + InviteTime;
            await db.Invites.InsertOneAsync(new() { Id = Secrets.Hash(code), GroupId = group, ExpiresAt = expires.UtcDateTime });
            // Behind the #, so browsers do not send the code to any server and it cannot end up in a log.
            return new Invite($"{settings.PublicUrl}/invite#{code}", expires);
        });
        signedIn.MapPost("/invites/use", async (UseInvite body, Caller caller, GroupAccess access, Database db, Views views, LiveUpdates live, PictureService pictures, TimeProvider clock) =>
        {
            var hash = Secrets.Hash(body.Code);
            var invite = await db.Invites.Find(i => i.Id == hash).FirstOrDefaultAsync();
            if (invite is null) throw new ProblemException(404, Codes.InviteInvalid, "This invite link does not work. It may have been used already.");
            if (invite.ExpiresAt <= clock.GetUtcNow().UtcDateTime) throw new ProblemException(410, Codes.InviteExpired, "This invite link has expired.");

            var isMember = await db.Groups.Find(g => g.Id == invite.GroupId && g.Members.Any(m => m.SteamId == caller.Player.Text())).AnyAsync();
            if (!isMember)
            {
                if ((await db.Invites.DeleteOneAsync(i => i.Id == hash)).DeletedCount == 0)
                    throw new ProblemException(404, Codes.InviteInvalid, "This invite link does not work. It may have been used already.");
                await Add(db, live, pictures, invite.GroupId, caller.Player);
            }
            return await views.Group(await access.Member(invite.GroupId, caller), default);
        }).RequireRateLimiting(AuthRoutes.RateLimit);
    }

    static async Task Add(Database db, LiveUpdates live, PictureService pictures, Guid group, SteamId player)
    {
        var id = player.Text();
        var result = await db.Groups.UpdateOneAsync(g => g.Id == group && !g.Members.Any(m => m.SteamId == id),
            Builders<GroupDoc>.Update.Push(g => g.Members, new() { SteamId = id }));
        if (result.ModifiedCount == 0) return;
        live.MemberAdded(group, player);
        pictures.LookSoon(player);
    }

    static async Task ChangeMember(
        Database db, Guid group, SteamId player, bool needsOtherAdmin, UpdateDefinition<GroupDoc> change, UpdateOptions? options = null)
    {
        var id = player.Text();
        var filter = Builders<GroupDoc>.Filter.Where(g => g.Id == group && g.Members.Any(m => m.SteamId == id));
        if (needsOtherAdmin) filter &= Builders<GroupDoc>.Filter.ElemMatch(g => g.Members, m => m.SteamId != id && m.IsAdmin);
        if ((await db.Groups.UpdateOneAsync(filter, change, options)).MatchedCount > 0) return;

        var isMember = await db.Groups.Find(g => g.Id == group && g.Members.Any(m => m.SteamId == id)).AnyAsync();
        throw isMember ? new ProblemException(409, Codes.LastAdmin, "The crew needs another admin first.") : ProblemException.NotFound();
    }
}

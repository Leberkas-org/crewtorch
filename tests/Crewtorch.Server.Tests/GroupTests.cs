using System.Collections.Immutable;
using System.Net;
using Crewtorch.Protocol;

namespace Crewtorch.Server.Tests;

public sealed class GroupTests(Mongo mongo) : IClassFixture<Mongo>, IDisposable
{
    readonly TestServer server = new(mongo.ConnectionString);

    public void Dispose() => server.Dispose();

    [Theory]
    [InlineData("/", "Crewtorch app")]
    [InlineData("/invite", "You are invited")]
    public async Task Browser_shows_what_this_is(string path, string text)
    {
        var page = await server.CreateClient().GetAsync(path);
        Assert.Equal("text/html", page.Content.Headers.ContentType?.MediaType);
        Assert.Contains(text, await page.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Only_server_admins_create_groups_by_default()
    {
        var ben = await server.SignIn(TestServer.Ben);
        await ben.PostRefused(Codes.NotAdmin, "/v1/groups", new CreateGroup("Mine"));
        using var open = new TestServer(mongo.ConnectionString, ("CREWTORCH_ANYONE_CAN_CREATE_GROUPS", "true"));
        var group = await (await open.SignIn(TestServer.Ben)).Post<Group>("/v1/groups", new CreateGroup("Mine"));
        Assert.True(group.Members.Single().IsAdmin);
    }

    [Fact]
    public async Task Player_can_be_added_before_the_first_sign_in()
    {
        var anna = await server.SignIn(TestServer.Admin);
        var group = await anna.Post<Group>("/v1/groups", new CreateGroup("Diggers"));
        for (var i = 0; i < 2; i++) group = await anna.Post<Group>($"/v1/groups/{group.Id}/members", new AddMember(TestServer.Ben.ToString()));
        Assert.Equal(2, group.Members.Count);
        var ben = await server.SignIn(TestServer.Ben);
        Assert.Equal(group.Id, (await ben.Get<ImmutableList<Group>>("/v1/groups")).Single().Id);
        await anna.PostRefused(Codes.InvalidRequest, $"/v1/groups/{group.Id}/members", new AddMember("Ben"));
    }

    [Fact]
    public async Task Group_always_keeps_an_admin()
    {
        var (anna, ben, _, group) = await server.Friends();
        var members = $"/v1/groups/{group}/members/";
        await anna.Refused(Codes.LastAdmin, HttpMethod.Put, members + anna.SteamId, new SetRole(false));
        await anna.Refused(Codes.LastAdmin, HttpMethod.Delete, members + anna.SteamId);
        await ben.Refused(Codes.NotAdmin, HttpMethod.Put, members + ben.SteamId, new SetRole(true));
        await anna.Put(members + ben.SteamId, new SetRole(true));

        // Both leave at the same time: one of them has to stay.
        var answers = await Task.WhenAll(anna.Send(HttpMethod.Delete, members + anna.SteamId), ben.Send(HttpMethod.Delete, members + ben.SteamId));
        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
    }

    [Fact]
    public async Task Invite_works_once()
    {
        var anna = await server.SignIn(TestServer.Admin);
        var group = await anna.Post<Group>("/v1/groups", new CreateGroup("Diggers"));
        var invite = await anna.Post<Invite>($"/v1/groups/{group.Id}/invites");
        Assert.StartsWith("https://crew.example/invite#", invite.Url);
        var use = new UseInvite(invite.Url.Split('#')[1]);

        // Somebody who is already a member does not use it up.
        await anna.Post<Group>("/v1/invites/use", use);
        var (ben, cleo) = (await server.SignIn(TestServer.Ben), await server.SignIn(TestServer.Cleo));
        var answers = await Task.WhenAll(ben.Send(HttpMethod.Post, "/v1/invites/use", use), cleo.Send(HttpMethod.Post, "/v1/invites/use", use));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.NotFound], answers.Select(a => a.StatusCode).Order());
        Assert.Equal(2, (await anna.Get<ImmutableList<Group>>("/v1/groups")).Single().Members.Count);
    }

    [Fact]
    public async Task Invite_expires_after_seven_days()
    {
        var (anna, _, _, group) = await server.Friends();
        var invite = await anna.Post<Invite>($"/v1/groups/{group}/invites");
        server.Clock.Advance(TimeSpan.FromDays(7));
        var dora = await server.SignIn(76561198000000009);
        await dora.PostRefused(Codes.InviteExpired, "/v1/invites/use", new UseInvite(invite.Url.Split('#')[1]));
        Assert.Empty(await dora.Get<ImmutableList<Group>>("/v1/groups"));
    }

    [Fact]
    public async Task Removed_host_loses_the_session_at_once()
    {
        var (anna, ben, _, group) = await server.Friends();
        var world = await anna.AddWorld(group);
        var session = await ben.Host(world);
        var last = await ben.Play(world, session, world.Head.Id, "played");
        using var live = await ben.Connect();
        await live.Next<Snapshot>();

        await anna.Delete($"/v1/groups/{group}/members/{ben.SteamId}");
        Assert.Equal(group, (await live.Next<GroupRemoved>()).GroupId);
        world = await anna.Look(world);
        Assert.Null(world.Hosting);
        Assert.Equal(last, world.Head.Id);
        await ben.PostRefused(Codes.NotFound, $"{Friend.Url(world)}/runs",
            new CommitRunRequest(Guid.NewGuid(), session, Friend.Save("more", last).Version));
    }

    [Fact]
    public async Task Stranger_cannot_tell_a_group_from_an_unknown_one()
    {
        var (anna, _, _, group) = await server.Friends();
        var world = await anna.AddWorld(group);
        var stranger = await server.SignIn(76561198000000009);
        var id = Guid.NewGuid();
        var version = Friend.Save("x", id).Version;
        var hash = world.Head.Files[0].Chunks[0];

        (HttpMethod Method, string Path, object? Body)[] requests =
        [
            (HttpMethod.Put, "", new CreateGroup("x")),
            (HttpMethod.Post, "/members", new AddMember(stranger.SteamId)),
            (HttpMethod.Put, $"/members/{anna.SteamId}", new SetRole(false)),
            (HttpMethod.Delete, $"/members/{anna.SteamId}", null),
            (HttpMethod.Delete, $"/members/{stranger.SteamId}", null),
            (HttpMethod.Post, "/invites", null),
            (HttpMethod.Post, "/chunks/missing", new FindMissingChunks([hash])),
            (HttpMethod.Get, $"/chunks/{hash}", null),
            (HttpMethod.Get, "/worlds", null),
            (HttpMethod.Post, "/worlds", new AddWorld(id, id, "x", "x", version)),
            (HttpMethod.Post, "/worlds", new AddWorld(id, world.Id, "x", "x", version)),
            (HttpMethod.Put, $"/worlds/{world.Id}", new RenameWorld("x")),
            (HttpMethod.Delete, $"/worlds/{world.Id}", null),
            (HttpMethod.Get, $"/worlds/{world.Id}/versions", null),
            (HttpMethod.Post, $"/worlds/{world.Id}/host", new TakeHostingRequest(id, id)),
            (HttpMethod.Post, $"/worlds/{world.Id}/take-over", new TakeOverRequest(id, id, id)),
            (HttpMethod.Post, $"/worlds/{world.Id}/end-session", new EndSessionRequest(id, id)),
            (HttpMethod.Post, $"/worlds/{world.Id}/hand-back", new HandBackRequest(id, id, id)),
            (HttpMethod.Post, $"/worlds/{world.Id}/runs", new CommitRunRequest(id, id, version)),
            (HttpMethod.Post, $"/worlds/{world.Id}/side-copies", new CommitSideCopyRequest(id, version)),
            (HttpMethod.Post, $"/worlds/{world.Id}/versions/{world.Head.Id}/push", new PushSideCopyRequest(id, id)),
            (HttpMethod.Post, $"/worlds/{world.Id}/versions/{world.Head.Id}/restore", new RestoreRequest(id, id, id)),
            (HttpMethod.Post, $"/worlds/{world.Id}/versions/{world.Head.Id}/pin", new SetPinnedRequest(id, true)),
            (HttpMethod.Post, $"/worlds/{world.Id}/versions/{world.Head.Id}/delete", new DeleteVersionRequest(id)),
        ];
        foreach (var (method, path, body) in requests)
        {
            var real = await stranger.Send(method, $"/v1/groups/{group}{path}", body);
            var unknown = await stranger.Send(method, $"/v1/groups/{Guid.NewGuid()}{path}", body);
            Assert.True(real.StatusCode == HttpStatusCode.NotFound, $"{method} {path}: {real.StatusCode}");
            Assert.Equal(await unknown.Content.ReadAsStringAsync(), await real.Content.ReadAsStringAsync());
        }
        var put = await stranger.PutChunk(group, hash, "start"u8.ToArray());
        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);

        // Every route with a group in it has to be in the list above.
        var routes = ((Microsoft.AspNetCore.Routing.EndpointDataSource)server.Services.GetService(typeof(Microsoft.AspNetCore.Routing.EndpointDataSource))!)
            .Endpoints.OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>().Count(e => e.RoutePattern.RawText!.Contains("{group"));
        Assert.Equal(requests.DistinctBy(r => (r.Method, r.Path.Replace(stranger.SteamId, anna.SteamId))).Count() + 1, routes);
    }
}

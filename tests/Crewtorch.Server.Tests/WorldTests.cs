using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Json;
using Crewtorch.Core;
using Crewtorch.Protocol;
using Crewtorch.Server.Data;
using Crewtorch.Server.Live;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace Crewtorch.Server.Tests;

public sealed class WorldTests(Mongo mongo) : IClassFixture<Mongo>, IDisposable
{
    readonly TestServer server = new(mongo.ConnectionString);

    public void Dispose() => server.Dispose();

    static Guid New() => Guid.NewGuid();

    [Fact]
    public async Task Worlds_can_be_added_listed_renamed_and_deleted()
    {
        var (anna, ben, _, group) = await server.Friends();
        var world = await ben.AddWorld(group, "Our valley");
        world = await anna.Look(world);
        Assert.Equal(("Our valley", "dirt-town", "Ben", null), (world.Name, world.Game, world.LastPlayedBy.DisplayName, world.Hosting));

        var (same, chunks) = Friend.Save("x");
        await ben.Upload(group, same, chunks);
        await ben.PostRefused(Codes.NameTaken, $"/v1/groups/{group}/worlds", new AddWorld(New(), New(), "OUR VALLEY", "g", same));
        await ben.Put(Friend.Url(world), new RenameWorld("Hill"));
        Assert.Equal("Hill", (await anna.Look(world)).Name);

        await ben.Refused(Codes.NotAdmin, HttpMethod.Delete, Friend.Url(world));
        var session = await ben.Host(world);
        Assert.Equal("Ben", (await anna.Refused("AlreadyHosted", HttpMethod.Delete, Friend.Url(world))).Host!.DisplayName);
        await ben.HandBack(world, session, world.Head.Id);
        await anna.Delete(Friend.Url(world));
        Assert.Empty(await anna.Get<ImmutableList<World>>($"/v1/groups/{group}/worlds"));
        Assert.Equal(0, await server.Db.Versions.CountDocumentsAsync(v => v.WorldId == world.Id));
    }

    [Fact]
    public async Task Adding_a_world_can_be_repeated()
    {
        var (anna, ben, _, group) = await server.Friends();
        var (version, chunks) = Friend.Save("start");
        await anna.Upload(group, version, chunks);
        var add = new AddWorld(New(), New(), "Valley", "g", version);
        var url = $"/v1/groups/{group}/worlds";
        Assert.Equal((await anna.Post<World>(url, add)).Id, (await anna.Post<World>(url, add)).Id);
        await ben.PostRefused(Codes.WorldExists, url, add);
        Assert.Single(await anna.Get<ImmutableList<World>>(url));
    }

    [Fact]
    public async Task Version_that_is_replaced_while_it_is_read_is_never_shown_without_files()
    {
        var (anna, _, _, group) = await server.Friends();
        var world = await anna.AddWorld(group);
        var session = await anna.Host(world);
        var run = New();
        var first = await anna.Play(world, session, world.Head.Id, "first", run);
        var old = await server.Db.Worlds.Find(w => w.Id == world.Id).SingleAsync();
        var second = await anna.Play(world, session, first, "second", run);

        var views = server.Services.GetRequiredService<Views>();
        var seen = await views.World(old, default);
        Assert.Equal(second, seen.Head.Id);
        Assert.Single(seen.Head.Files);
        Assert.All(await views.Versions(old, default), v => Assert.Single(v.Files));
    }

    [Fact]
    public async Task Fifty_attempts_to_host_give_one_session()
    {
        var (anna, ben, cleo, group) = await server.Friends();
        var world = await anna.AddWorld(group);
        var friends = new[] { anna, ben, cleo };
        var answers = await Task.WhenAll(Enumerable.Range(0, 50).Select(i =>
            friends[i % 3].Send(HttpMethod.Post, $"{Friend.Url(world)}/host", new TakeHostingRequest(New(), New()))));
        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.OK);
        foreach (var refused in answers.Where(a => a.StatusCode != HttpStatusCode.OK))
            Assert.Equal((await anna.Look(world)).Hosting!.Host, (await refused.Content.ReadFromJsonAsync(ProtocolJson.Default.Problem))!.Host);
    }

    [Fact]
    public async Task Friends_take_turns()
    {
        var (anna, ben, _, group) = await server.Friends();
        var world = await anna.AddWorld(group);
        var session = await anna.Host(world);
        var run = New();
        var head = await anna.Play(world, session, world.Head.Id, "autosave", run);
        head = await anna.Play(world, session, head, "after digging", run);
        await anna.PostRefused("LastVersionMissing", $"{Friend.Url(world)}/hand-back", new HandBackRequest(New(), session, New()));
        await anna.HandBack(world, session, head);

        session = await ben.Host(world);
        world = await ben.Look(world);
        Assert.Equal("after digging"u8.ToArray(), await ben.Download(group, world.Head));
        Assert.Equal([head, world.Head.ParentId!.Value], (await ben.History(world)).Select(v => v.Id));
        var problem = await anna.PostRefused("NotHosting", $"{Friend.Url(world)}/runs",
            new CommitRunRequest(New(), session, Friend.Save("late", head).Version));
        Assert.Equal("Ben", problem.Host!.DisplayName);
    }

    [Fact]
    public async Task Member_takes_over_only_from_an_absent_host()
    {
        var (anna, ben, cleo, group) = await server.Friends();
        var world = await anna.AddWorld(group);
        var session = await ben.Host(world);
        var last = await ben.Play(world, session, world.Head.Id, "played");
        var takeOver = $"{Friend.Url(world)}/take-over";
        Assert.Equal(HostActivity.Preparing, (await cleo.PostRefused("HostBusy", takeOver, new TakeOverRequest(New(), session, New()))).Activity);
        await cleo.PostRefused("NotAdmin", $"{Friend.Url(world)}/end-session", new EndSessionRequest(New(), session));

        server.Clock.Advance(TimeSpan.FromSeconds(90));
        var done = await cleo.Post<Done>(takeOver, new TakeOverRequest(New(), session, New()));
        Assert.Equal(last, done.HeadId);
        await ben.PostRefused("NotHosting", $"{Friend.Url(world)}/hand-back", new HandBackRequest(New(), session, last));

        await anna.Post<Done>($"{Friend.Url(world)}/end-session", new EndSessionRequest(New(), done.SessionId!.Value));
        Assert.Null((await anna.Look(world)).Hosting);
    }

    [Fact]
    public async Task Repeated_requests_get_the_same_answer()
    {
        var (anna, _, _, group) = await server.Friends();
        var world = await anna.AddWorld(group);
        var take = new TakeHostingRequest(New(), New());
        Assert.Equal(await anna.Post<Done>($"{Friend.Url(world)}/host", take), await anna.Post<Done>($"{Friend.Url(world)}/host", take));

        var (version, chunks) = Friend.Save("played", world.Head.Id);
        await anna.Upload(group, version, chunks);
        var commit = new CommitRunRequest(New(), take.NewSessionId, version);
        Assert.Equal(await anna.Post<Done>($"{Friend.Url(world)}/runs", commit), await anna.Post<Done>($"{Friend.Url(world)}/runs", commit));
        Assert.Equal(2, (await anna.History(world)).Count);
    }

    [Fact]
    public async Task Commit_that_was_interrupted_is_completed_once()
    {
        var (anna, ben, _, group) = await server.Friends();
        var world = await anna.AddWorld(group);
        var session = await anna.Host(world);
        var (version, chunks) = Friend.Save("played", world.Head.Id);
        await anna.Upload(group, version, chunks);

        // This is what a server leaves behind when it stops after the first of the two writes.
        await server.Db.Versions.InsertOneAsync(new VersionDoc
        {
            Id = version.Id,
            GroupId = group,
            WorldId = world.Id,
            TouchedAt = server.Clock.GetUtcNow().UtcDateTime,
            Files = [.. version.Files.Select(f => new FileDoc { Path = f.Path, Size = f.Size, Sha256 = f.Sha256, Chunks = [.. f.Chunks] })],
        });
        using var restarted = new TestServer(mongo.ConnectionString) { DatabaseName = server.DatabaseName };
        anna = await restarted.SignIn(TestServer.Admin);
        Assert.Equal(world.Head.Id, (await anna.Look(world)).Head.Id);

        var runs = $"{Friend.Url(world)}/runs";
        var other = version with { Files = [version.Files[0] with { Path = "other.save" }] };
        await anna.PostRefused("VersionExists", runs, new CommitRunRequest(New(), session, other));
        var commit = new CommitRunRequest(New(), session, version);
        await anna.Post<Done>(runs, commit);
        await anna.Post<Done>(runs, commit);
        Assert.Equal([version.Id, world.Head.Id], (await anna.History(world)).Select(v => v.Id));
    }

    [Fact]
    public async Task Side_copy_can_be_pushed_when_nobody_hosts()
    {
        var (anna, ben, _, group) = await server.Friends();
        var world = await anna.AddWorld(group);
        var session = await ben.Host(world);
        var copy = await anna.SideCopy(world, world.Head.Id, "mine");
        var push = $"{Friend.Url(world)}/versions/{copy}/push";
        await anna.PostRefused("AlreadyHosted", push, new PushSideCopyRequest(New(), world.Head.Id));
        var head = await ben.Play(world, session, world.Head.Id, "theirs");
        await ben.HandBack(world, session, head);
        Assert.Equal(head, (await anna.PostRefused("HeadMoved", push, new PushSideCopyRequest(New(), world.Head.Id))).HeadId);
        await anna.Post<Done>(push, new PushSideCopyRequest(New(), head));

        var history = await anna.History(world);
        Assert.Equal(copy, (await anna.Look(world)).Head.Id);
        Assert.Equal(VersionKind.SideCopy, history.Single(v => v.Id == head).Kind);
    }

    [Fact]
    public async Task Restore_pin_and_delete()
    {
        var (anna, ben, cleo, group) = await server.Friends();
        var world = await anna.AddWorld(group);
        var first = world.Head.Id;
        var session = await ben.Host(world);
        server.Clock.Advance(TimeSpan.FromHours(1));
        var head = await ben.Play(world, session, first, "bad idea");
        string Url(Guid version, string what) => $"{Friend.Url(world)}/versions/{version}/{what}";
        await cleo.PostRefused("AlreadyHosted", Url(first, "restore"), new RestoreRequest(New(), head, New()));
        await ben.HandBack(world, session, head);

        await cleo.PostRefused("HeadMoved", Url(first, "restore"), new RestoreRequest(New(), first, New()));
        var restored = New();
        await cleo.Post<Done>(Url(first, "restore"), new RestoreRequest(New(), head, restored));
        world = await ben.Look(world);
        Assert.Equal((restored, VersionKind.Restored, "Cleo"), (world.Head.Id, world.Head.Kind, world.Head.Author.DisplayName));
        Assert.Equal("Ben", world.LastPlayedBy.DisplayName);
        Assert.Equal("start"u8.ToArray(), await ben.Download(group, world.Head));

        await cleo.Post<Done>(Url(first, "pin"), new SetPinnedRequest(New(), true));
        Assert.True((await ben.History(world)).Single(v => v.Id == first).Pinned);
        await cleo.PostRefused("NotAdmin", Url(head, "delete"), new DeleteVersionRequest(New()));
        await anna.PostRefused("IsHead", Url(restored, "delete"), new DeleteVersionRequest(New()));
        await anna.Post<Done>(Url(head, "delete"), new DeleteVersionRequest(New()));
        await anna.PostRefused("VersionNotFound", Url(head, "delete"), new DeleteVersionRequest(New()));
        Assert.Equal([restored, first], (await ben.History(world)).Select(v => v.Id));
    }

    [Fact]
    public async Task Broken_requests_are_refused()
    {
        var (anna, _, _, group) = await server.Friends();
        var world = await anna.AddWorld(group);
        await anna.PostRefused(Codes.InvalidRequest, $"{Friend.Url(world)}/host", new TakeHostingRequest(Guid.Empty, New()));
        foreach (var body in new[] { "{}", "[]", "nonsense", "{\"requestId\":null,\"newSessionId\":null}" })
        {
            var answer = await anna.Http.PostAsync($"{Friend.Url(world)}/host", new StringContent(body, null, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        }
        Assert.Null((await anna.Look(world)).Hosting);
    }
}

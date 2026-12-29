using Crewtorch.Core;
using Crewtorch.Protocol;

namespace Crewtorch.Server.Tests;

public sealed class LiveTests(Mongo mongo) : IClassFixture<Mongo>, IDisposable
{
    readonly TestServer server = new(mongo.ConnectionString);

    public void Dispose() => server.Dispose();

    [Fact]
    public async Task Members_see_changes_as_they_happen()
    {
        var (anna, ben, _, group) = await server.Friends();
        using var live = await ben.Connect();
        Assert.Equal(group, (await live.Next<Snapshot>()).Groups.Single().Id);

        var world = await anna.AddWorld(group);
        Assert.Equal(world.Id, (await live.Next<WorldChanged>()).World.Id);
        var started = DateTime.UtcNow;
        var session = await anna.Host(world);
        Assert.Equal("Anna", (await live.Shows(HostActivity.Preparing)).World.Hosting!.Host.DisplayName);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(2));
        await anna.HandBack(world, session, world.Head.Id);
        await live.Next<WorldChanged>(m => m.World.Hosting is null);
        await anna.Put($"/v1/groups/{group}/members/{ben.SteamId}", new SetRole(true));
        await live.Next<GroupChanged>(m => m.Group.Members.Single(x => x.Player.SteamId == ben.SteamId).IsAdmin);
        await anna.Delete(Friend.Url(world));
        await live.Next<WorldRemoved>();

        using var again = await ben.Connect();
        Assert.Empty((await again.Next<Snapshot>()).Worlds);
    }

    [Fact]
    public async Task New_member_gets_the_group_without_reconnecting()
    {
        var anna = await server.SignIn(TestServer.Admin);
        var group = await anna.Post<Group>("/v1/groups", new CreateGroup("Diggers"));
        var ben = await server.SignIn(TestServer.Ben);
        using var live = await ben.Connect();
        Assert.Empty((await live.Next<Snapshot>()).Groups);
        await anna.Post<Group>($"/v1/groups/{group.Id}/members", new AddMember(ben.SteamId));
        await live.Next<Snapshot>(m => m.Groups.Count == 1);
    }

    [Fact]
    public async Task Host_details_are_shown_and_a_silent_host_goes_offline()
    {
        var (anna, ben, cleo, group) = await server.Friends();
        var world = await anna.AddWorld(group);
        var session = await anna.Host(world);
        using var host = await anna.Connect();
        using var live = await ben.Connect();
        var saved = server.Clock.GetUtcNow().AddMinutes(-1);
        await host.Send(new HostStatus(world.Id, session, HostActivity.Playing, 3, saved));
        var hosting = (await live.Shows(HostActivity.Playing)).World.Hosting!;
        Assert.Equal((3, saved), (hosting.Players, hosting.LastSaveAt));
        var contact = server.Clock.GetUtcNow();

        // Somebody else cannot report for the host.
        using var other = await cleo.Connect();
        await other.Send(new HostStatus(world.Id, session, HostActivity.Idle));

        for (var i = 0; i < 6; i++)
        {
            server.Clock.Advance(TimeSpan.FromSeconds(5));
            await live.Send(new Pong());
        }
        await live.Next<Ping>();
        Assert.Equal(HostActivity.Playing, (await ben.Look(world)).Hosting!.Activity);
        for (var i = 0; i < 12; i++)
        {
            server.Clock.Advance(TimeSpan.FromSeconds(5));
            await live.Send(new Pong());
            await Task.Delay(20);
        }
        hosting = (await live.Shows(HostActivity.Offline)).World.Hosting!;
        Assert.Equal((session, contact), (hosting.SessionId, hosting.LastContactAt!.Value));

        using var back = await anna.Connect();
        await back.Send(new HostStatus(world.Id, session, HostActivity.Playing));
        Assert.Null((await live.Shows(HostActivity.Playing)).World.Hosting!.Players);
    }

    [Fact]
    public async Task Host_is_unknown_for_two_minutes_after_a_restart()
    {
        var (anna, _, _, group) = await server.Friends();
        var world = await anna.AddWorld(group);
        var session = await anna.Host(world);

        using var restarted = new TestServer(mongo.ConnectionString) { DatabaseName = server.DatabaseName };
        var ben = await restarted.SignIn(TestServer.Ben);
        Assert.Equal(HostActivity.Unknown, (await ben.Look(world)).Hosting!.Activity);
        await ben.PostRefused("HostUnknown", $"{Friend.Url(world)}/take-over", new TakeOverRequest(Guid.NewGuid(), session, Guid.NewGuid()));
        restarted.Clock.Advance(TimeSpan.FromMinutes(2));
        var hosting = (await ben.Look(world)).Hosting!;
        Assert.Equal(HostActivity.Offline, hosting.Activity);
        Assert.NotNull(hosting.LastContactAt);
    }

    [Fact]
    public async Task Host_hears_about_newer_progress_even_after_being_offline()
    {
        var (anna, ben, _, group) = await server.Friends();
        var world = await anna.AddWorld(group);
        await anna.Host(world);
        using var live = await anna.Connect();
        await live.Next<Snapshot>();
        var copy = await ben.SideCopy(world, world.Head.Id, "newer");
        Assert.Equal((copy, "Ben"), (await live.Next<NewerProgressExists>() is var m ? m.VersionId : default, m.Player.DisplayName));
        using var again = await anna.Connect();
        Assert.Equal(copy, (await again.Next<NewerProgressExists>()).VersionId);
    }

    [Fact]
    public async Task Nonsense_closes_only_that_connection()
    {
        var (anna, ben, _, _) = await server.Friends();
        using var good = await anna.Connect();
        using var bad = await ben.Connect();
        await good.Next<Snapshot>();
        await bad.Next<Snapshot>();
        await bad.SendText("nonsense");
        await Assert.ThrowsAnyAsync<Exception>(async () => { while (await bad.Next() is not null) { } throw new IOException("closed"); });
        await anna.Post<Group>("/v1/groups", new CreateGroup("Still there"));
        await good.Next<Snapshot>(m => m.Groups.Count == 2);
    }
}

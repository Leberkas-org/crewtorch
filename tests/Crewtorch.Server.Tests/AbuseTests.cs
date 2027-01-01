using System.Net;
using System.Net.WebSockets;
using Crewtorch.Core;
using Crewtorch.Protocol;
using Crewtorch.Server.Data;
using Crewtorch.Server.Storage;
using Crewtorch.Server.Worlds;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace Crewtorch.Server.Tests;

/// <summary>Bad moments and people who do not play fair.</summary>
public sealed class AbuseTests(Mongo mongo) : IClassFixture<Mongo>
{
    /// <summary>Lets a test do something right before a world is written.</summary>
    sealed class Hook(WorldStore real) : IWorldStore
    {
        public Func<Task>? BeforeCreate, BeforeReplace;
        public Task<(WorldDoc Doc, WorldState State)?> Load(Guid world) => real.Load(world);
        public Task<GroupDoc?> Group(Guid group) => real.Group(group);
        public Task<bool> IsFull(Guid group) => real.IsFull(group);
        public Task Prepare(Guid group, Guid world, SaveVersion version) => real.Prepare(group, world, version);
        public Task Delete(WorldDoc world) => real.Delete(world);
        public Task RemoveVersion(VersionId version) => real.RemoveVersion(version);

        public async Task Create(WorldDoc world)
        {
            if (Interlocked.Exchange(ref BeforeCreate, null) is { } first) await first();
            await real.Create(world);
        }

        public async Task Replace(WorldDoc world, long expectedRevision)
        {
            if (Interlocked.Exchange(ref BeforeReplace, null) is { } first) await first();
            await real.Replace(world, expectedRevision);
        }
    }

    (TestServer Server, Hook Hook) WithHook()
    {
        var server = new TestServer(mongo.ConnectionString)
        {
            Extra = s => s.AddSingleton<WorldStore>().AddSingleton<Hook>().AddSingleton<IWorldStore>(p => p.GetRequiredService<Hook>()),
        };
        return (server, server.Services.GetRequiredService<Hook>());
    }

    [Fact]
    public async Task World_added_by_two_servers_at_once_keeps_its_files()
    {
        var (server, hook) = WithHook();
        using var _ = server;
        using var second = new TestServer(mongo.ConnectionString) { DatabaseName = server.DatabaseName };
        var (anna, _, _, group) = await server.Friends();
        var again = await second.SignIn(TestServer.Admin);
        var (version, chunks) = Friend.Save("precious");
        await anna.Upload(group, version, chunks);
        var add = new AddWorld(Guid.NewGuid(), Guid.NewGuid(), "V", "g", version);
        var url = $"/v1/groups/{group}/worlds";
        hook.BeforeCreate = () => again.Post<World>(url, add);

        await anna.PostRefused(Codes.TryAgain, url, add);
        var world = await anna.Post<World>(url, add);
        server.Clock.Advance(TimeSpan.FromHours(25));
        await server.Services.GetRequiredService<Housekeeping>().Run(default);
        Assert.Equal("precious"u8.ToArray(), await anna.Download(group, world.Head));
    }

    [Fact]
    public async Task Removed_member_cannot_return_with_an_old_invite()
    {
        using var server = new TestServer(mongo.ConnectionString);
        var (anna, ben, _, group) = await server.Friends();
        await anna.Put($"/v1/groups/{group}/members/{ben.SteamId}", new SetRole(true));
        var invite = await ben.Post<Invite>($"/v1/groups/{group}/invites");
        await anna.Delete($"/v1/groups/{group}/members/{ben.SteamId}");
        await ben.PostRefused(Codes.InviteInvalid, "/v1/invites/use", new UseInvite(invite.Url.Split('#')[1]));
    }

    [Fact]
    public async Task Member_removed_while_starting_to_host_does_not_stay_the_host()
    {
        var (server, hook) = WithHook();
        using var _ = server;
        var (anna, ben, _, group) = await server.Friends();
        var world = await anna.AddWorld(group);
        Task removal = Task.CompletedTask;
        hook.BeforeReplace = async () =>
        {
            removal = anna.Delete($"/v1/groups/{group}/members/{ben.SteamId}");
            await Patient.Until(async () => !await server.Db.Groups.Find(g => g.Id == group && g.Members.Any(m => m.SteamId == ben.SteamId)).AnyAsync(), "removed");
        };
        await ben.Send(HttpMethod.Post, $"{Friend.Url(world)}/host", new TakeHostingRequest(Guid.NewGuid(), Guid.NewGuid()));
        await removal;
        Assert.Null((await anna.Look(world)).Hosting);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Interrupted_removal_is_finished_by_repeating_or_by_housekeeping(bool repeat)
    {
        var (server, hook) = WithHook();
        using var _ = server;
        var (anna, ben, _, group) = await server.Friends();
        var world = await anna.AddWorld(group);
        await ben.Host(world);
        hook.BeforeReplace = () => throw new TimeoutException("The database is gone.");
        var url = $"/v1/groups/{group}/members/{ben.SteamId}";
        Assert.False((await anna.Send(HttpMethod.Delete, url)).IsSuccessStatusCode);
        Assert.NotNull((await anna.Look(world)).Hosting);
        if (repeat) await anna.Delete(url);
        else await server.Services.GetRequiredService<Housekeeping>().Run(default);
        Assert.Null((await anna.Look(world)).Hosting);
    }

    [Fact]
    public async Task Stranger_cannot_keep_the_live_updates_busy()
    {
        using var server = new TestServer(mongo.ConnectionString);
        var (anna, _, _, _) = await server.Friends();
        using var line = await (await server.SignIn(76561198000000009)).Connect();
        await line.Next<Snapshot>();
        var closed = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            for (var i = 0; i < 1000; i++) await line.Send(new HostStatus(Guid.NewGuid(), Guid.NewGuid(), HostActivity.Playing));
            await line.Closed();
            throw new IOException("closed");
        });
        Assert.IsNotAssignableFrom<OperationCanceledException>(closed); // That would be our own patience.
        // One player with very many connections: the oldest ones are closed.
        var lines = new List<LiveLine>();
        for (var i = 0; i < 12; i++)
        {
            lines.Add(await anna.Connect());
            await lines[i].Next<Snapshot>();
            server.Clock.Advance(TimeSpan.FromSeconds(1));
        }
        await lines[0].Closed();
        await lines[1].Closed();
        lines.ForEach(l => l.Dispose());
    }

    [Fact]
    public async Task App_that_stops_reading_is_disconnected_when_its_device_is_revoked()
    {
        using var server = new TestServer(mongo.ConnectionString);
        var (anna, ben, _, group) = await server.Friends();
        // A real connection, because only that one gets stuck when nobody reads.
        using var real = new TestServer(mongo.ConnectionString, ("Logging:LogLevel:Microsoft.AspNetCore.Hosting.Diagnostics", "Information")) { DatabaseName = server.DatabaseName };
        real.UseKestrel(0);
        real.StartServer();
        var port = real.ClientOptions.BaseAddress.Port;
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", "Bearer " + ben.Token);
        await socket.ConnectAsync(new($"ws://127.0.0.1:{port}/v1/live"), default);

        using var http = new HttpClient { BaseAddress = new($"http://127.0.0.1:{port}") };
        http.DefaultRequestHeaders.Authorization = new("Bearer", anna.Token);
        var talker = new Friend(real, http, new(anna.Token, anna.SteamId));
        var (one, chunks) = Friend.Save("x");
        await talker.Upload(group, one, chunks);
        var large = one with { Files = [.. Enumerable.Range(0, 1000).Select(i => one.Files[0] with { Path = new string('p', 200) + i })] };
        var world = await talker.Post<World>($"/v1/groups/{group}/worlds", new AddWorld(Guid.NewGuid(), Guid.NewGuid(), "V", "g", large));
        for (var i = 0; i < 40; i++) await talker.Put(Friend.Url(world), new RenameWorld("V" + i));

        http.DefaultRequestHeaders.Authorization = new("Bearer", ben.Token);
        foreach (var device in await talker.Get<System.Collections.Immutable.ImmutableList<Device>>("/v1/devices")) await talker.Delete("/v1/devices/" + device.Id);
        await Patient.Until(() => real.Log.Any(l => l.Contains("Request finished") && l.Contains("/v1/live")), "the server gives up");
        // If the server still waited for this app, reading now would bring everything up to an orderly end.
        await Assert.ThrowsAsync<WebSocketException>(async () =>
        {
            var buffer = new byte[1 << 16];
            while ((await socket.ReceiveAsync(buffer, Patient.Token)).MessageType != WebSocketMessageType.Close) { }
        });
    }

    [Fact]
    public async Task Unfinished_uploads_cannot_fill_the_disk()
    {
        using var server = new TestServer(mongo.ConnectionString, ("CREWTORCH_GROUP_LIMIT_MB", "1"), ("CREWTORCH_MAX_VERSION_MB", "1"));
        var (_, ben, _, group) = await server.Friends();
        var stored = 0;
        for (var i = 0; i < 12; i++)
        {
            var (version, chunks) = Friend.Save([.. BitConverter.GetBytes(i), .. new byte[1 << 20]]);
            if ((await ben.PutChunk(group, version.Files[0].Chunks[0], chunks[0])).IsSuccessStatusCode) stored++;
        }
        Assert.Equal(5, stored);
    }

    [Fact]
    public async Task Strangers_do_not_start_anything()
    {
        using var server = new TestServer(mongo.ConnectionString);
        var stranger = await server.SignIn(76561198000000009);
        var (anna, _, _, group) = await server.Friends();
        var world = await anna.AddWorld(group);
        await stranger.PostRefused(Codes.NotFound, $"{Friend.Url(world)}/host", new TakeHostingRequest(Guid.NewGuid(), Guid.NewGuid()));
        // The same world can be used again right after it was found not to exist.
        var id = Guid.NewGuid();
        var (version, chunks) = Friend.Save("later");
        await anna.Upload(group, version, chunks);
        var requests = Enumerable.Range(0, 20).Select(_ => anna.Send(HttpMethod.Post, $"/v1/groups/{group}/worlds/{id}/host", new TakeHostingRequest(Guid.NewGuid(), Guid.NewGuid()))).ToList();
        await anna.Post<World>($"/v1/groups/{group}/worlds", new AddWorld(Guid.NewGuid(), id, "Later", "g", version));
        Assert.All(await Task.WhenAll(requests), r => Assert.True(r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.OK or HttpStatusCode.Conflict));
    }

    sealed class Proxy : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, go) =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse("172.18.0.2");
                return go(context);
            });
            next(app);
        };
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("172.18.0.0/16", false)]
    public async Task Proxy_that_is_not_trusted_is_reported(string trusted, bool warns)
    {
        using var server = new TestServer(mongo.ConnectionString, ("CREWTORCH_TRUSTED_PROXIES", trusted)) { Extra = s => s.AddSingleton<IStartupFilter, Proxy>() };
        var browser = server.Browser();
        browser.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.9");
        for (var i = 0; i < 3; i++) await browser.GetAsync("/v1/server");
        Assert.Equal(warns ? 1 : 0, server.Log.Count(l => l.Contains("CREWTORCH_TRUSTED_PROXIES")));
    }
}

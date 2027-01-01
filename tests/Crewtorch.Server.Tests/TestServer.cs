using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Crewtorch.Core;
using Crewtorch.Protocol;
using Crewtorch.Server.Auth;
using Crewtorch.Server.Data;
using Crewtorch.Server.Pictures;
using Crewtorch.Server.Worlds;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Crewtorch.Server.Tests;

sealed class TestServer(string mongo, params (string Name, string Value)[] settings) : WebApplicationFactory<Program>, ILoggerProvider
{
    public const ulong Admin = 76561198000000001, Ben = 76561198000000002, Cleo = 76561198000000003;

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2027, 1, 1, 20, 0, 0, TimeSpan.Zero));
    public FakeSteam Steam { get; } = new();
    public ConcurrentQueue<string> Log { get; } = [];
    public string DatabaseName { get; init; } = "test_" + Guid.NewGuid().ToString("N");
    public Action<IServiceCollection>? Extra { get; init; }
    public Database Db => Services.GetRequiredService<Database>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("CREWTORCH_PUBLIC_URL", "https://crew.example");
        builder.UseSetting("CREWTORCH_MONGODB", mongo);
        builder.UseSetting("CREWTORCH_DATABASE", DatabaseName);
        builder.UseSetting("CREWTORCH_SERVER_ADMINS", Admin.ToString());
        foreach (var (name, value) in settings) builder.UseSetting(name, value);
        builder.ConfigureLogging(log => log.AddProvider(this).SetMinimumLevel(LogLevel.Trace));
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            services.AddHttpClient<SteamClient>().ConfigurePrimaryHttpMessageHandler(() => Steam);
            services.AddHttpClient<SteamPictures>().ConfigurePrimaryHttpMessageHandler(() => Steam);
            Extra?.Invoke(services);
        });
    }

    public HttpClient Browser() => CreateClient(new() { AllowAutoRedirect = false });

    public async Task<Friend> SignIn(ulong player, string name = "")
    {
        const string secret = "the app's secret";
        var browser = Browser();
        var start = await browser.GetAsync($"/v1/auth/start?challenge={Secrets.Hash(secret)}&port=50000");
        var state = StateOf(start.Headers.Location!);
        var back = await browser.GetAsync(QueryHelpers.AddQueryString("/v1/auth/callback?state=" + state,
            FakeSteam.SignIn(start.Headers.Location!.ToString(), player)));
        Assert.Equal(HttpStatusCode.Redirect, back.StatusCode);
        var code = QueryHelpers.ParseQuery(back.Headers.Location!.Query)["code"].ToString();
        var answer = await browser.PostAsJsonAsync("/v1/auth/token", new ExchangeCode(code, secret, "PC"), ProtocolJson.Default.ExchangeCode);
        var signedIn = (await answer.Content.ReadFromJsonAsync(ProtocolJson.Default.SignedIn))!;
        browser.DefaultRequestHeaders.Authorization = new("Bearer", signedIn.Token);
        browser.DefaultRequestHeaders.Add(WorldRoutes.AppVersionHeader, "1.0.0");
        var friend = new Friend(this, browser, signedIn);
        if (name != "") await friend.Put("/v1/me", new SetDisplayName(name));
        return friend;
    }

    public static string StateOf(Uri steamPage) =>
        QueryHelpers.ParseQuery(new Uri(QueryHelpers.ParseQuery(steamPage.Query)["openid.return_to"]!).Query)["state"]!;

    /// <summary>Anna is the admin, Ben and Cleo are members.</summary>
    public async Task<(Friend Anna, Friend Ben, Friend Cleo, Guid Group)> Friends()
    {
        var (anna, ben, cleo) = (await SignIn(Admin, "Anna"), await SignIn(Ben, "Ben"), await SignIn(Cleo, "Cleo"));
        var group = await anna.Post<Group>("/v1/groups", new CreateGroup("Diggers"));
        foreach (var friend in new[] { ben, cleo }) await anna.Post<Group>($"/v1/groups/{group.Id}/members", new AddMember(friend.SteamId));
        return (anna, ben, cleo, group.Id);
    }

    ILogger ILoggerProvider.CreateLogger(string category) => new Logger(category, Log);

    sealed class Logger(string category, ConcurrentQueue<string> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? e, Func<TState, Exception?, string> format) =>
            lines.Enqueue($"{level} {category} {format(state, e)} {e}");
    }
}

/// <summary>A signed-in player with an app that does exactly what it is told.</summary>
sealed class Friend(TestServer server, HttpClient http, SignedIn signedIn)
{
    public string SteamId => signedIn.SteamId;
    public string Token => signedIn.Token;
    public HttpClient Http => http;

    static JsonTypeInfo Info(Type type) => ProtocolJson.Default.GetTypeInfo(type)!;

    public Task<HttpResponseMessage> Send(HttpMethod method, string url, object? body = null) => http.SendAsync(new(method, url)
    {
        Content = body is null ? null : new StringContent(JsonSerializer.Serialize(body, Info(body.GetType())), Encoding.UTF8, "application/json"),
    });

    static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (T)JsonSerializer.Deserialize(await response.Content.ReadAsStringAsync(), Info(typeof(T)))!;
    }

    public async Task<T> Get<T>(string url) => await Read<T>(await Send(HttpMethod.Get, url));
    public async Task<T> Post<T>(string url, object? body = null) => await Read<T>(await Send(HttpMethod.Post, url, body));
    public async Task Put(string url, object body) => (await Send(HttpMethod.Put, url, body)).EnsureSuccessStatusCode();
    public async Task Delete(string url) => (await Send(HttpMethod.Delete, url)).EnsureSuccessStatusCode();

    public async Task<Problem> Refused(string code, HttpMethod method, string url, object? body = null)
    {
        var response = await Send(method, url, body);
        var problem = await response.Content.ReadFromJsonAsync(ProtocolJson.Default.Problem);
        Assert.Equal(code, problem!.Code);
        Assert.Equal((int)response.StatusCode, problem.Status);
        return problem;
    }

    public Task<Problem> PostRefused(string code, string url, object body) => Refused(code, HttpMethod.Post, url, body);

    public static (VersionUpload Version, List<byte[]> Chunks) Save(byte[] content, Guid? basedOn = null, Guid? run = null)
    {
        var chunks = content.Chunk(Wire.ChunkSize).ToList();
        static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
        return (new(Guid.NewGuid(), run ?? Guid.NewGuid(), "build-1",
            [new("valley.save", content.Length, Hash(content), [.. chunks.Select(Hash)])], basedOn), chunks);
    }

    public static (VersionUpload Version, List<byte[]> Chunks) Save(string content, Guid? basedOn = null, Guid? run = null) =>
        Save(Encoding.UTF8.GetBytes(content), basedOn, run);

    public async Task<int> Upload(Guid group, VersionUpload version, List<byte[]> chunks)
    {
        var hashes = version.Files.SelectMany(f => f.Chunks).ToImmutableList();
        var missing = await Post<MissingChunks>($"/v1/groups/{group}/chunks/missing", new FindMissingChunks(hashes));
        foreach (var hash in missing.Hashes) (await PutChunk(group, hash, chunks[hashes.IndexOf(hash)])).EnsureSuccessStatusCode();
        return missing.Hashes.Count;
    }

    public Task<HttpResponseMessage> PutChunk(Guid group, string hash, byte[] data) =>
        http.PutAsync($"/v1/groups/{group}/chunks/{hash}", new ByteArrayContent(data));

    public async Task<byte[]> Download(Guid group, Protocol.Version version)
    {
        using var all = new MemoryStream();
        foreach (var hash in version.Files.Single().Chunks) all.Write(await http.GetByteArrayAsync($"/v1/groups/{group}/chunks/{hash}"));
        return all.ToArray();
    }

    public async Task<World> AddWorld(Guid group, string name = "Our valley", string content = "start")
    {
        var (version, chunks) = Save(content);
        await Upload(group, version, chunks);
        return await Post<World>($"/v1/groups/{group}/worlds", new AddWorld(Guid.NewGuid(), Guid.NewGuid(), name, "dirt-town", version));
    }

    public async Task<Guid> Host(World world) =>
        (await Post<Done>($"{Url(world)}/host", new TakeHostingRequest(Guid.NewGuid(), Guid.NewGuid()))).SessionId!.Value;

    public async Task<Guid> Play(World world, Guid session, Guid basedOn, string content, Guid? run = null)
    {
        var (version, chunks) = Save(content, basedOn, run);
        await Upload(world.GroupId, version, chunks);
        return (await Post<Done>($"{Url(world)}/runs", new CommitRunRequest(Guid.NewGuid(), session, version))).HeadId;
    }

    public Task<Done> HandBack(World world, Guid session, Guid last) =>
        Post<Done>($"{Url(world)}/hand-back", new HandBackRequest(Guid.NewGuid(), session, last));

    public async Task<Guid> SideCopy(World world, Guid basedOn, string content)
    {
        var (version, chunks) = Save(content, basedOn);
        await Upload(world.GroupId, version, chunks);
        await Post<Done>($"{Url(world)}/side-copies", new CommitSideCopyRequest(Guid.NewGuid(), version));
        return version.Id;
    }

    public Task<ImmutableList<Protocol.Version>> History(World world) => Get<ImmutableList<Protocol.Version>>($"{Url(world)}/versions");
    public async Task<World> Look(World world) => (await Get<ImmutableList<World>>($"/v1/groups/{world.GroupId}/worlds")).Single(w => w.Id == world.Id);
    public static string Url(World world) => $"/v1/groups/{world.GroupId}/worlds/{world.Id}";

    public async Task<LiveLine> Connect()
    {
        var client = server.Server.CreateWebSocketClient();
        client.ConfigureRequest = r => r.Headers.Authorization = "Bearer " + Token;
        return new(await client.ConnectAsync(new("ws://localhost/v1/live"), default));
    }
}

sealed class LiveLine(WebSocket socket) : IDisposable
{
    static CancellationToken Soon => new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token;

    public Task Send(LiveMessage message) =>
        socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message, ProtocolJson.Default.LiveMessage), WebSocketMessageType.Text, true, Soon);

    public Task SendText(string text) => socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, Soon);

    /// <returns>Null when the server closed the connection.</returns>
    public async Task<LiveMessage?> Next()
    {
        using var all = new MemoryStream();
        var buffer = new byte[4096];
        while (true)
        {
            var part = await socket.ReceiveAsync(buffer, Soon);
            if (part.MessageType == WebSocketMessageType.Close) return null;
            all.Write(buffer, 0, part.Count);
            if (part.EndOfMessage) return LiveMessage.Read(all.ToArray());
        }
    }

    public async Task<T> Next<T>(Func<T, bool>? fits = null) where T : LiveMessage
    {
        while (true)
        {
            var message = await Next();
            Assert.NotNull(message);
            if (message is T wanted && (fits is null || fits(wanted))) return wanted;
        }
    }

    public Task<WorldChanged> Shows(HostActivity activity) => Next<WorldChanged>(m => m.World.Hosting?.Activity == activity);

    public async Task Closed()
    {
        while (await Next() is not null) { }
    }

    public void Dispose() => socket.Dispose();
}

using System.Net.WebSockets;
using Crewtorch.Client.Files;
using Crewtorch.Client.Server;
using Crewtorch.Client.Worlds;
using Crewtorch.Core;
using Crewtorch.Games;
using Crewtorch.Server.Tests;

namespace Crewtorch.Client.Tests;

/// <summary>Runs faster than real time, so waiting for minutes takes seconds.</summary>
sealed class FastClock(DateTimeOffset start, double speed) : TimeProvider
{
    readonly long begin = System.GetTimestamp();

    public override DateTimeOffset GetUtcNow() => start + System.GetElapsedTime(begin) * speed;
    public override long GetTimestamp() => GetUtcNow().Ticks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        System.CreateTimer(callback, state, Scale(dueTime), Scale(period));

    TimeSpan Scale(TimeSpan time) => time == Timeout.InfiniteTimeSpan ? time : time / speed;
}

/// <summary>Writes saves like Dirt Town: sets the old one aside and then writes the new one bit by bit.</summary>
sealed class FakeGame(TimeProvider clock, Shape shape, SteamId player) : IGameWatch
{
    int starts;
    public string? Running { get; private set; }
    public string? InstalledBuild { get; set; } = "100";
    public LiveDetails Live => Running is null ? LiveDetails.None : new(true, 2, null);

    public void Start() => Running = "game-" + ++starts;
    public void Close() => Running = null;

    public void Save(string path, byte[] content) => shape.Write(path, content, player, clock.GetUtcNow().UtcDateTime, TimeSpan.FromMilliseconds(5));
}

/// <summary>The network cable of one PC.</summary>
sealed class Cable(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    CancellationTokenSource plugged = new();

    /// <summary>Return true to lose the answer to this request after the server has worked on it.</summary>
    public Func<HttpRequestMessage, bool> LosesAnswer { get; set; } = _ => false;
    public Func<HttpRequestMessage, bool> Fails { get; set; } = _ => false;
    public List<string> Sent { get; } = [];

    public bool IsPlugged => !plugged.IsCancellationRequested;
    public void Unplug() => plugged.Cancel();
    public void Plug() => plugged = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        if (!IsPlugged || Fails(request)) throw new HttpRequestException("No network.");
        lock (Sent) Sent.Add($"{request.Method} {request.RequestUri!.AbsolutePath}");
        var response = await base.SendAsync(request, stop);
        if (!IsPlugged || LosesAnswer(request)) throw new HttpRequestException("The answer was lost.");
        return response;
    }

    public async Task<WebSocket> Connect(WebSocketClient client, Uri address, CancellationToken stop)
    {
        if (!IsPlugged) throw new HttpRequestException("No network.");
        var socket = await client.ConnectAsync(address, stop);
        plugged.Token.Register(socket.Abort);
        return socket;
    }

    public abstract class WebSocketClient
    {
        public abstract Task<WebSocket> ConnectAsync(Uri address, CancellationToken stop);
    }
}

/// <summary>One player's PC with the app and the game.</summary>
sealed class TestPc : IAsyncDisposable
{
    sealed class Sockets(TestServer server, string token) : Cable.WebSocketClient
    {
        public override Task<WebSocket> ConnectAsync(Uri address, CancellationToken stop)
        {
            var client = server.Server.CreateWebSocketClient();
            client.ConfigureRequest = r => r.Headers.Authorization = "Bearer " + token;
            return client.ConnectAsync(address, stop);
        }
    }

    public const double Speed = 40;
    Sockets sockets = null!;
    ClientFolder? folder;
    CrewClient? client;

    public string Root { get; } = Directory.CreateTempSubdirectory("crewtorch-pc-").FullName;
    public Friend Friend { get; }
    public SteamId Player { get; }
    public Game Game { get; }
    public Shape Shape { get; }
    public FakeGame Play { get; }
    public Cable Cable { get; private set; } = null!;
    public FastClock Clock { get; }
    public Action<string>? OnFileStep { get; set; }
    public CrewClient Client => client!;
    public string Saves => Game.SaveFolder(Player);
    public string Data => Path.Combine(Root, "data");

    public TestPc(TestServer server, Friend friend, Shape? shape = null)
    {
        (Friend, Player, Shape) = (friend, new(ulong.Parse(friend.SteamId)), shape ?? Shape.File);
        Clock = new(server.Clock.GetUtcNow(), Speed);
        Play = new(Clock, Shape, Player);
        Use(server);
        Game = Shape.Game.In(Root);
        Directory.CreateDirectory(Saves);
        StartApp();
    }

    TestServer used = null!;
    public void Use(TestServer server) => (used, Cable, sockets) = (server, new(server.Server.CreateHandler()), new(server, Friend.Token));

    /// <summary>A connection that was closed cannot be used again.</summary>
    public void Renew() => Use(used);

    public void StartApp()
    {
        folder = new(Data);
        client = new(folder, new(new("http://localhost"), Friend.Token, Cable), Player, Clock, _ => Play, _ => Game,
            new(step => OnFileStep?.Invoke(step)), (address, stop) => Cable.Connect(sockets, address, stop), TimeSpan.FromSeconds(1) / Speed);
    }

    public async Task StopApp()
    {
        if (client is not null) await client.DisposeAsync();
        folder?.Dispose();
        (client, folder) = (null, null);
    }

    public Task<WebSocket> Connect(Uri address, CancellationToken stop) => Cable.Connect(sockets, address, stop);
    public ClientFolder Folder => folder!;
    public string WorldFolder(Guid world) => Path.Combine(Data, "worlds", $"localhost_80_{Player.Value}", world.ToString());
    public Notes Notes(Guid world)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return SharedWorldActor.NotesIn(WorldFolder(world)).Read()!; }
            catch (Exception e) when (attempt < 50 && e is (IOException or UnauthorizedAccessException)) { Thread.Sleep(5); } // The app is writing.
        }
    }
    public WorldStatus? Status(Guid world) => client!.State.Worlds.GetValueOrDefault(world);

    public async Task<WorldStatus> Until(Guid world, Func<WorldStatus, bool> fits, string what)
    {
        for (var i = 0; i < 1000; i++)
        {
            if (Status(world) is { } status && fits(status)) return status;
            await Task.Delay(10);
        }
        throw new TimeoutException($"Not reached: {what}. Now: {Status(world)}. Online: {client!.State}");
    }

    public Task<WorldStatus> Until(Guid world, Phase phase) => Until(world, s => s.Phase == phase, phase.ToString());
    public Task<WorldStatus> Until(Guid world, Question question) => Until(world, s => s.Question == question, question.ToString());

    /// <summary>Nothing of this world is left in the game folder and nothing is waiting.</summary>
    public Task<WorldStatus> Quiet(Guid world) =>
        Until(world, s => s.Phase == Phase.Idle && !s.HasUnsentSave && !s.IsMine && !Directory.EnumerateFileSystemEntries(Saves, "valley*.save").Any(), "everything done");

    public async Task Ask(Guid world, Wish wish) => Assert.Null(await client!.Ask(world, wish));

    public async Task Host(Guid world)
    {
        await Until(world, s => s.World is not null && client!.State.IsOnline, "online");
        await Ask(world, new Wish.Host());
        await Until(world, Phase.Ready);
    }

    public string InGame(string name = "valley.save") => Path.Combine(Saves, name);
    public bool Has(string name = "valley.save") => Shape.Exists(InGame(name));
    public byte[] Read(string name = "valley.save") => File.ReadAllBytes(Shape.FileIn(InGame(name)));
    public void Delete(string name = "valley.save") => Shape.Delete(InGame(name));

    /// <summary>A save the player made earlier.</summary>
    public void Put(byte[] content, string name = "valley.save") => Shape.Write(InGame(name), content, Player, Clock.GetUtcNow().UtcDateTime, TimeSpan.Zero);
    public void Save(uint tick, string body, string name = "valley.save") => Play.Save(InGame(name), TestFolder.Save(tick, body));

    public async ValueTask DisposeAsync()
    {
        await StopApp();
        if (!Directory.Exists(Root)) return;
        for (var attempt = 0; ; attempt++)
        {
            try { Directory.Delete(Root, true); return; }
            // A look at a save that was under way when the app stopped still has its copy open for a moment.
            catch (Exception e) when (attempt < 50 && e is (IOException or UnauthorizedAccessException)) { await Task.Delay(20); }
        }
    }
}

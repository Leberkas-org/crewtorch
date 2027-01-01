using System.Collections.Concurrent;
using System.Diagnostics;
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
    int starts, looks;
    string? running;

    /// <summary>The app reads this every time it looks at the world.</summary>
    public string? Running { get { Interlocked.Increment(ref looks); return running; } }
    public string? InstalledBuild { get; set; } = "100";
    public LiveDetails Live => running is null ? LiveDetails.None : new(true, 2, null);

    public void Start() => running = "game-" + ++starts;
    public void Close() => running = null;

    /// <summary>The app has looked around often enough to have done whatever it would do.</summary>
    public Task Looks()
    {
        var enough = Volatile.Read(ref looks) + 30;
        return Patient.Until(() => Volatile.Read(ref looks) >= enough, "the app looks");
    }

    public void Save(string path, byte[] content) => shape.Write(path, content, player, clock.GetUtcNow().UtcDateTime, TimeSpan.FromMilliseconds(5));
}

/// <summary>The network cable of one PC.</summary>
sealed class Cable(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    CancellationTokenSource plugged = new();

    /// <summary>Return true to lose the answer to this request after the server has worked on it.</summary>
    public Func<HttpRequestMessage, bool> LosesAnswer { get; set; } = _ => false;
    public Func<HttpRequestMessage, bool> Fails { get; set; } = _ => false;
    public ConcurrentQueue<string> Sent { get; } = [];

    /// <summary>Requests the server is working on.</summary>
    public int Running => Volatile.Read(ref running);
    int running;

    public bool IsPlugged => !plugged.IsCancellationRequested;
    public void Unplug() => plugged.Cancel();
    public void Plug() => plugged = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        if (!IsPlugged || Fails(request)) throw new HttpRequestException("No network.");
        Interlocked.Increment(ref running);
        try
        {
            Sent.Enqueue($"{request.Method} {request.RequestUri!.AbsolutePath}");
            var response = await base.SendAsync(request, stop);
            if (!IsPlugged || LosesAnswer(request)) throw new HttpRequestException("The answer was lost.");
            return response;
        }
        finally { Interlocked.Decrement(ref running); }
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
        for (var watch = Stopwatch.StartNew(); ;)
        {
            try { return SharedWorldActor.NotesIn(WorldFolder(world)).Read()!; }
            catch (Exception e) when (watch.Elapsed < Patient.Longest && e is (IOException or UnauthorizedAccessException)) { Thread.Sleep(5); } // The app is writing.
        }
    }
    public WorldStatus? Status(Guid world) => client!.State.Worlds.GetValueOrDefault(world);

    public async Task<WorldStatus> Until(Guid world, Func<WorldStatus, bool> fits, string what)
    {
        WorldStatus? found = null;
        await Patient.Until(() => (found = Status(world)) is { } status && fits(status), () => $"{what}. Now: {Status(world)}. Online: {client!.State}");
        return found!;
    }

    public Task SeesHostOffline(Guid world, TestServer server) =>
        Passes(server, () => Status(world)?.World?.Hosting is { Activity: HostActivity.Offline } && client!.State.IsOnline);

    /// <summary>Time passes on the server in steps this app can follow. In one jump it would seem to be offline itself.</summary>
    public Task Passes(TestServer server, Func<bool> until) => Patient.Until(async () =>
    {
        if (until()) return true;
        await Task.Run(() => server.Clock.Advance(TimeSpan.FromSeconds(30)));
        await Play.Looks();
        return false;
    }, "enough time has passed");

    public Task<WorldStatus> Until(Guid world, Phase phase) => Until(world, s => s.Phase == phase, phase.ToString());
    public Task<WorldStatus> Until(Guid world, Question question) => Until(world, s => s.Question == question, question.ToString());

    /// <summary>Nothing of this world is left in the game folder and nothing is waiting.</summary>
    public Task<WorldStatus> Quiet(Guid world) =>
        Until(world, s => s.Phase == Phase.Idle && !s.HasUnsentSave && !s.IsMine && !Directory.EnumerateFileSystemEntries(Saves, "valley*.save").Any(), "everything done");

    /// <summary>The connection can be lost for a moment while the server's clock moves, so "not reachable" is no answer.</summary>
    public async Task Ask(Guid world, Wish wish)
    {
        Sentence? no = null;
        await Patient.Until(async () => (no = await client!.Ask(world, wish)) is not { Text: Say.CannotReachNow }, $"{wish} is answered");
        Assert.Null(no);
    }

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
        for (var watch = Stopwatch.StartNew(); ;)
        {
            try { Directory.Delete(Root, true); return; }
            // A look at a save that was under way when the app stopped still has its copy open for a moment.
            catch (Exception e) when (watch.Elapsed < Patient.Longest && e is (IOException or UnauthorizedAccessException)) { await Task.Delay(20); }
        }
    }
}

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Crewtorch.Client;
using Crewtorch.Client.Files;
using Crewtorch.Client.Server;
using Crewtorch.Core;
using Crewtorch.Protocol;

// Two players hand a world back and forth through the real server, with the real command-line client and a fake game.
// Clients and games are killed at random moments and the server is restarted. No finished save may get lost.
//
// Usage: Crewtorch.Handovers <crewtorch-cli.exe> <compose project> <port> <handovers> [seed] [folder [start=<a copy of a real save>]]

if (args is ["play", _, _, _, _, var player]) return FolderGame.Play(args[1], int.Parse(args[2], CultureInfo.InvariantCulture), int.Parse(args[3], CultureInfo.InvariantCulture), args[4], player);
if (args is ["play", ..]) return FakeGame.Play(args[1], int.Parse(args[2], CultureInfo.InvariantCulture), int.Parse(args[3], CultureInfo.InvariantCulture), args[4]);
if (args is not [var cli, var project, var port, var count, ..]) { Console.WriteLine("Usage: Crewtorch.Handovers <crewtorch-cli.exe> <compose project> <port> <handovers> [seed] [folder [start=<a copy of a real save>]]"); return 2; }

var seed = args.Length > 4 ? int.Parse(args[4], CultureInfo.InvariantCulture) : Environment.TickCount;
var folders = args.Contains("folder");
string Hash(string save) => folders ? FolderGame.Hash(save) : SaveFiles.Hash(save);
var random = new Random(seed);
var server = new Uri($"http://127.0.0.1:{port}");
var root = Directory.CreateTempSubdirectory("crewtorch-handovers-").FullName;
Console.WriteLine($"seed {seed}, {root}");

var anna = new Pc($"a{seed}", "76561198000000001", root, cli, project, server, folders);
var ben = new Pc($"b{seed}", "76561198000000002", root, cli, project, server, folders);
var group = await anna.Api.CreateGroup("Handovers " + seed);
await anna.Api.AddMember(group.Id, ben.Player.Value.ToString(CultureInfo.InvariantCulture));
var start = Path.Combine(root, folders ? "SaveGame_1" : "start.save");
if (args.FirstOrDefault(a => a.StartsWith("start=", StringComparison.Ordinal)) is { } real) FolderGame.Copy(real["start=".Length..], start);
else if (folders) FolderGame.Create(start, "76561198000000001");
else File.WriteAllBytes(start, FakeGame.Content(1, random));
// Another run may just restart the server.
var shared = "";
for (var i = 0; shared.Length == 0; i++)
{
    try { shared = await anna.Run("share", group.Id.ToString(), start, "World"); }
    catch (InvalidOperationException e) when (i < 5 && e.Message.Contains("cannot be reached", StringComparison.Ordinal)) { await Task.Delay(1000); }
}
var worldId = Guid.Parse(shared.Trim().Split(' ', '\n')[^1]);

var (kills, crashes, restarts, takeovers, saves) = (0, 0, 0, 0, 0);
var watch = Stopwatch.StartNew();
AppDomain.CurrentDomain.UnhandledException += (_, _) => Client.KillAll();
for (var turn = 1; turn <= int.Parse(count, CultureInfo.InvariantCulture); turn++)
{
    var (me, other) = random.Next(2) == 0 ? (anna, ben) : (ben, anna);
    var head = await Head();
    var client = me.Start("host", worldId.ToString());
    if (random.Next(4) == 0) client = await KillAndContinue(me, client);
    await client.Says(": Ready.");
    var placed = me.Placed();
    Require(Hash(placed) == head.Files[0].Sha256, "The placed save is not the current version.");

    var crash = random.Next(8) == 0;
    var game = me.StartGame(placed, random.Next(1, 4), crash);
    if (random.Next(3) == 0) client = await KillAndContinue(me, client);
    if (random.Next(10) == 0) { restarts++; Compose.Run(project, "restart", "-t", "2", "server"); }
    await game.WaitForExitAsync();
    Require(game.ExitCode is not 5, "Somebody got the character of another player.");
    var finished = me.Finished();
    saves += finished.Count;
    var last = finished.LastOrDefault();

    if (game.ExitCode == 3)
    {
        // Nobody can see that this save is a mix. It is shared, but the good one before it stays.
        crashes++;
        var mix = Hash(placed);
        client.Type("stop");
        await client.Ends();
        await IsStored(mix, "after a crash between two files");
        if (last is not null) await IsStored(last, "after a crash between two files");
    }
    else if (crash)
    {
        crashes++;
        await client.Says("not complete");
        var half = Hash(placed);
        client.Type("ok");
        await client.Says(": Ready.");
        if (last is not null) await IsStored(last, "after a crash of the game");
        client.Type("stop");
        await client.Ends();
        Require(Hash(placed) == half, "A file that is not shared was changed.");
        if (folders) Directory.Delete(placed, true);
        else File.Delete(placed);
    }
    else if (me == ben && random.Next(4) == 0)
    {
        // Ben's PC dies at a random moment, Anna is an admin and takes over, both have progress, and Ben returns.
        takeovers++;
        client.Kill();
        var hers = anna.Start("take-over", worldId.ToString());
        await hers.Says(": Ready.");
        await anna.StartGame(anna.Placed(), 1, false).WaitForExitAsync();
        var annas = anna.Finished()[^1];
        saves++;
        hers.Type("stop");
        await hers.Ends();
        await IsStored(annas, "after the takeover");

        var back = ben.Start("watch");
        await back.Ends();
        await IsStored(last!, "after Ben returned");
        if ((await Head()).Files[0].Sha256 != last && back.Text.Contains("NeedsDecision"))
        {
            var push = random.Next(2) == 0;
            await ben.Start(push ? "use-mine" : "use-theirs", worldId.ToString()).Ends();
            Require((await Head()).Files[0].Sha256 == (push ? last : annas), "The choice was not carried out.");
            await IsStored(annas, "after the choice");
            await IsStored(last!, "after the choice");
        }
    }
    else
    {
        if (random.Next(4) == 0) client = await KillAndContinue(me, client);
        client.Type("stop");
        if (random.Next(4) == 0)
        {
            await Task.Delay(random.Next(1500));
            client.Kill();
            kills++;
            // The wish to hand back may not have been written down yet.
            var again = me.Start("watch");
            await Task.Delay(1500);
            again.Kill();
            if ((await World()).Hosting is not null) await me.Start("stop-hosting", worldId.ToString()).Ends(0, 1);
            // This one may have been killed while it moved the save out. The next start finishes that.
            await me.Start("watch").Ends();
        }
        else await client.Ends();
        await IsStored(last!, "after handing back");
        Require((await Head()).Files[0].Sha256 == last, "The current version is not the last save.");
    }

    foreach (var pc in new[] { anna, ben })
        Require(!Directory.EnumerateFileSystemEntries(pc.Saves).Any(), $"Something was left in the game folder of {pc.Name}: {string.Join(", ", Directory.EnumerateFileSystemEntries(pc.Saves))}");
    Require((await World()).Hosting is null, "Somebody is still hosting.");
    Console.WriteLine($"{turn} handovers, now by {me.Name}{(crash ? " (game crashed)" : "")}, {saves} saves, {kills} clients killed, {crashes} games crashed, {restarts} server restarts, {takeovers} takeovers, {watch.Elapsed:m\\:ss}");
}
Directory.Delete(root, true);
Console.WriteLine("OK");
return 0;

async Task<World> World() => await Try(async () => (await anna.Api.Worlds(group.Id)).Single(w => w.Id == worldId));
async Task<Crewtorch.Protocol.Version> Head() => (await World()).Head;

async Task IsStored(string hash, string when)
{
    var history = await Try(() => anna.Api.Versions(group.Id, worldId));
    Require(history.Exists(v => v.Files[0].Sha256 == hash), $"A finished save is lost {when}.");
}

static async Task<T> Try<T>(Func<Task<T>> work)
{
    for (var i = 0; ; i++)
    {
        try { return await work(); }
        catch (ServerUnreachableException) when (i < 60) { await Task.Delay(250); }
    }
}

async Task<Client> KillAndContinue(Pc pc, Client client)
{
    await Task.Delay(random.Next(1500));
    client.Kill();
    kills++;
    return pc.Start("host", worldId.ToString());
}

void Require(bool condition, string problem)
{
    if (condition) return;
    throw new InvalidOperationException($"{problem} Look in {root}.");
}

sealed class Pc
{
    static readonly string Me = Environment.ProcessPath!;
    readonly string appData, cli, game;
    readonly bool folders;
    readonly Dictionary<string, string> environment;
    string report = "";
    int games;

    public Pc(string name, string steamId, string root, string cli, string project, Uri server, bool folders)
    {
        (Name, this.cli, this.folders, Player) = (name, cli, folders, new(ulong.Parse(steamId, CultureInfo.InvariantCulture)));
        appData = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        Saves = Directory.CreateDirectory(Path.Combine(appData, "Dirt Town", (Player.Value - SteamId.FirstIndividual).ToString(CultureInfo.InvariantCulture), "saves")).FullName;

        // A copy with its own name, because the client recognises a game by the name of its process.
        game = Path.Combine(Path.GetDirectoryName(Me)!, $"crewtorch-fake-{name}.exe");
        File.Copy(Me, game, overwrite: true);
        var definitions = Path.Combine(appData, "games.json");
        File.WriteAllText(definitions, $$"""
            [{"id":"dirt-town","name":"Fake Town","steamAppId":0,"processName":"crewtorch-fake-{{name}}",
              "saveFolder":"%APPDATA%/Dirt Town/{steamAccountId}/saves","rules":"{{(folders ? "schedule-1" : "dirt-town")}}"}]
            """);

        // Steam cannot be scripted, so the signed-in device is stored in the database directly.
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        Compose.Run(project, "exec", "-T", "db", "mongosh", "--quiet", "--eval",
            $"db.getSiblingDB('crewtorch').devices.insertOne({{_id: UUID('{Guid.NewGuid()}'), SteamId: '{steamId}', TokenHash: '{hash}', Name: 'test', CreatedAt: new Date(), LastUsedAt: new Date()}})");
        var data = Path.Combine(appData, "crewtorch");
        using (var folder = new ClientFolder(data)) folder.Remember(server, new(token, steamId));
        Api = new(server, token);
        environment = new() { ["APPDATA"] = appData, ["CREWTORCH_DATA"] = data, ["CREWTORCH_GAMES"] = definitions };
    }

    public string Name { get; }
    public SteamId Player { get; }
    public string Saves { get; }
    public ServerApi Api { get; }

    public Client Start(params string[] command) => new(Name, cli, command, environment);

    public async Task<string> Run(params string[] command)
    {
        var client = Start(command);
        await client.Ends();
        return client.Text;
    }

    public string Placed() => folders
        ? Directory.EnumerateDirectories(Saves, "SaveGame_*").Single()
        : Directory.EnumerateFiles(Saves, "*.save").OrderByDescending(File.GetLastWriteTimeUtc).First();

    public Process StartGame(string save, int saves, bool crash)
    {
        report = Path.Combine(appData, $"finished-{++games}.txt");
        File.WriteAllText(report, "");
        return Process.Start(new ProcessStartInfo(game, ["play", save, saves.ToString(CultureInfo.InvariantCulture), crash ? "1" : "0", report, .. folders ? [Player.Value.ToString(CultureInfo.InvariantCulture)] : Array.Empty<string>()]) { CreateNoWindow = true })!;
    }

    public List<string> Finished() => [.. File.ReadAllLines(report)];
}

/// <summary>The running command-line client.</summary>
sealed class Client
{
    static readonly List<Process> Running = [];
    readonly Process process;
    readonly ConcurrentQueue<string> lines = [];
    readonly string name;
    int seen;

    public Client(string pc, string cli, string[] command, Dictionary<string, string> environment)
    {
        name = $"{pc}: {string.Join(' ', command)}";
        var start = new ProcessStartInfo(cli, command) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var (key, value) in environment) start.Environment[key] = value;
        process = Process.Start(start)!;
        lock (Running) Running.Add(process);
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) lines.Enqueue($"{DateTime.Now:mm:ss.f} {e.Data}"); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lines.Enqueue(e.Data); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    public string Text => string.Join('\n', lines);

    /// <summary>Waits for a line that was not there at the last call.</summary>
    public async Task Says(string text)
    {
        for (var wait = Stopwatch.StartNew(); wait.Elapsed < TimeSpan.FromSeconds(60); await Task.Delay(50))
        {
            var all = lines.ToArray();
            for (; seen < all.Length; seen++)
                if (all[seen].Contains(text, StringComparison.Ordinal)) { seen++; return; }
            if (process.HasExited) break;
        }
        throw new TimeoutException($"{name} never said \"{text}\":\n{Text}");
    }

    public void Type(string text)
    {
        process.StandardInput.WriteLine(text);
        process.StandardInput.Flush();
    }

    public async Task Ends(params int[] accepted)
    {
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try { await process.WaitForExitAsync(patience.Token); }
        catch (OperationCanceledException) { throw new TimeoutException($"{name} does not end:\n{Text}"); }
        if (process.ExitCode is not (0 or 3) && !accepted.Contains(process.ExitCode)) throw new InvalidOperationException($"{name} ended with {process.ExitCode}:\n{Text}");
    }

    public static void KillAll()
    {
        lock (Running)
            foreach (var process in Running.Where(p => !p.HasExited)) process.Kill();
    }

    public void Kill()
    {
        process.Kill();
        process.WaitForExit();
    }
}

static class FakeGame
{
    /// <summary>Between 1 and 10 MB, and mostly the same as before, like real saves.</summary>
    static readonly byte[] Ground = Make(new Random(5), 9 << 20);

    static byte[] Make(Random random, int size)
    {
        var data = new byte[size];
        random.NextBytes(data);
        return data;
    }

    public static byte[] Content(uint tick, Random random)
    {
        const string site = "sites/valley/valley.toml";
        return [.. "DIGSAVEG"u8, .. BitConverter.GetBytes(41), 1, 2, 3, 4, 5, 6, 7, 8, .. BitConverter.GetBytes(site.Length), .. Encoding.UTF8.GetBytes(site),
            .. BitConverter.GetBytes(tick), .. Ground.AsSpan(0, random.Next(1 << 20, Ground.Length)), .. Make(random, 100_000), 1, 0, 0, 0, 5, .. "truck"u8];
    }

    public static int Play(string save, int saves, int crash, string report)
    {
        var random = new Random();
        var tick = BitConverter.ToUInt32(File.ReadAllBytes(save).AsSpan(24 + 24, 4));
        for (var i = 0; i < saves + crash; i++)
        {
            // A good save that is overwritten with half a save at once is gone before anybody can copy it. The real game waits minutes.
            Thread.Sleep(i == saves ? 5000 : random.Next(300, 2500));
            var content = Content(++tick, random);
            var set = save + ".aside";
            File.Move(save, set, overwrite: true);
            using (var file = new FileStream(save, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            {
                foreach (var part in content.Chunk(1 << 20))
                {
                    if (i == saves && file.Length > content.Length / 2) { file.Flush(); file.Close(); File.Delete(set); return 1; }
                    file.Write(part);
                    file.Flush();
                    Thread.Sleep(random.Next(20));
                }
            }
            File.Delete(set);
            File.AppendAllText(report, Convert.ToHexStringLower(SHA256.HashData(content)) + "\n");
        }
        Thread.Sleep(random.Next(500));
        return 0;
    }
}

static class Compose
{
    public static void Run(string project, params string[] command)
    {
        using var docker = Process.Start(new ProcessStartInfo("docker", ["compose", "-p", project, .. command]) { RedirectStandardError = true, RedirectStandardOutput = true })!;
        _ = docker.StandardError.ReadToEndAsync();
        var output = docker.StandardOutput.ReadToEnd();
        docker.WaitForExit();
        if (docker.ExitCode != 0) throw new InvalidOperationException("docker: " + output);
    }
}

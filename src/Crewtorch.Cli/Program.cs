using System.Diagnostics;
using Crewtorch.Client;
using Crewtorch.Client.Files;
using Crewtorch.Client.Server;
using Crewtorch.Client.Worlds;
using Crewtorch.Games;
using Crewtorch.Protocol;

const string Help = """
    Usage: crewtorch-cli <command>

      sign-in <server address>     Sign in with Steam in the browser
      sign-out                     Forget this device
      saves                        List crews and their saves
      create-crew <name>           Create a crew
      invite <crew>                Create an invite link
      join <invite link>           Join a crew
      share <crew> <file> <name>   Share a copy of a private save
      history <save>               List the versions of a save
      host <save>                  Host until you stop hosting
      take-over <save>             Host a save whose host is gone
      stop-hosting <save>          Stop hosting once everything is uploaded
      use-mine <save>              Continue with your version
      use-theirs <save>            Continue with the other version, yours stays in the history
      restore <save> <version>     Make an old version the current one
      watch                        Finish what was interrupted

    <save> and <crew> are a name or an ID. While hosting, type "stop" to stop hosting.
    Stopping with Ctrl+C loses nothing: "watch" or "host" continues later.
    """;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
try
{
    return await Run();
}
catch (OperationCanceledException)
{
    return 130;
}
catch (Exception e) when (e is Stop or RefusedException or ServerUnreachableException or UnexpectedFileException or IOException or InvalidDataException)
{
    await Console.Error.WriteLineAsync(e.Message);
    return 1;
}

async Task<int> Run()
{
    if (args is [] or ["--help" or "-h" or "help", ..])
    {
        Console.WriteLine(Help);
        return args is [] ? 2 : 0;
    }
    using var folder = Open();
    if (args is ["sign-in", var address])
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var server) || server.Scheme is not ("https" or "http")) throw new Stop("The server address is not valid.");
        using var anonymous = new ServerApi(server, null);
        await anonymous.Info(stop.Token);
        var signedIn = await SteamSignIn.Run(anonymous, Environment.MachineName, page =>
        {
            Console.WriteLine($"Continue in the browser: {page}");
            Process.Start(new ProcessStartInfo(page.ToString()) { UseShellExecute = true })?.Dispose();
        }, stop.Token);
        folder.Remember(server, signedIn);
        Console.WriteLine($"Signed in as {signedIn.DisplayName ?? signedIn.SteamId}.");
        return 0;
    }

    var me = folder.SignedIn() ?? throw new Stop("Sign in first: crewtorch-cli sign-in <server address>");
    using var api = new ServerApi(me.Server, me.Token);
    switch (args)
    {
        case ["sign-out"]:
            if ((await api.Devices(stop.Token)).Find(d => d.IsThisDevice) is { } device) await api.RemoveDevice(device.Id, stop.Token);
            folder.ForgetAccount();
            return 0;
        case ["saves"]:
            foreach (var group in await api.Groups(stop.Token))
            {
                Console.WriteLine($"{group.Name}  ({string.Join(", ", group.Members.Select(m => Name(m.Player)))})");
                foreach (var world in await api.Worlds(group.Id, stop.Token))
                    Console.WriteLine($"  {world.Name}  {world.Id}  last played by {Name(world.LastPlayedBy)} {world.LastPlayedAt.ToLocalTime():g}, "
                        + (world.Hosting is { } h ? $"{Name(h.Host)}: {h.Activity}" : "free"));
            }
            return 0;
        case ["create-crew", var name]:
            Console.WriteLine((await api.CreateGroup(name, stop.Token)).Id);
            return 0;
        case ["invite", var name]:
            Console.WriteLine((await api.Invite((await FindGroup(api, name)).Id, stop.Token)).Url);
            return 0;
        case ["join", var link]:
            Console.WriteLine($"You are now in {(await api.UseInvite(link[(link.LastIndexOf('#') + 1)..], stop.Token)).Name}.");
            return 0;
        case ["history", var name]:
            var shown = await FindWorld(api, name);
            foreach (var v in await api.Versions(shown.GroupId, shown.Id, stop.Token))
                Console.WriteLine($"{v.Id}  {v.CreatedAt.ToLocalTime():g}  {Name(v.Author)}  {v.Kind}{(v.Pinned ? ", pinned" : "")}{(v.Id == shown.Head.Id ? ", current" : "")}");
            return 0;
        case ["restore", var name, var version]:
            var old = await FindWorld(api, name);
            if (!Guid.TryParse(version, out var id)) throw new Stop("Use the ID from \"history\".");
            await api.Restore(old.GroupId, old.Id, id, new(Guid.NewGuid(), old.Head.Id, Guid.NewGuid()), stop.Token);
            Console.WriteLine("Restored.");
            return 0;
        case ["share", ..] or ["host", _] or ["take-over", _] or ["stop-hosting", _] or ["use-mine", _] or ["use-theirs", _] or ["watch"]:
            await using (var client = new CrewClient(folder, api, me.Player, games: FindGame)) return await Work(client, api);
        default:
            await Console.Error.WriteLineAsync(Help);
            return 2;
    }
}

async Task<int> Work(CrewClient client, ServerApi api)
{
    if (args is ["share", var into, var path, var title])
    {
        path = Path.GetFullPath(path);
        var game = Games().FirstOrDefault(g => g.FindSave(path) is not null) ?? throw new Stop("This is not a save of a supported game.");
        var added = await client.AddWorld((await FindGroup(api, into)).Id, title, game, game.FindSave(path)!, _ => { }, stop.Token);
        Console.WriteLine(added.Id);
        return 0;
    }

    var lines = new Printer();
    client.Changed += lines.Print;
    if (args is ["watch"])
    {
        while (!client.State.HasSnapshot || client.State.Worlds.Values.Any(w => w.IsMine || w.HasUnsentSave || w.Phase is not (Phase.Idle or Phase.NeedsDecision)))
            await Task.Delay(200, stop.Token);
        return 0;
    }

    var world = Guid.TryParse(args[1], out var id) ? id : (await FindWorld(api, args[1])).Id;
    while (!client.State.HasSnapshot || !client.State.Worlds.ContainsKey(world)) await Task.Delay(50, stop.Token);
    WorldStatus Now() => client.State.Worlds.GetValueOrDefault(world) ?? throw new Stop("This save is no longer there.");

    Wish? wish = args[0] switch
    {
        // It may have been asked for already, before the app was closed.
        "host" => Now().IsMine || Now().Phase == Phase.Taking ? null : new Wish.Host(),
        "take-over" => new Wish.TakeOver(Now().World?.Hosting?.SessionId ?? throw new Stop("Nobody is hosting this save.")),
        "stop-hosting" => new Wish.HandBack(),
        "use-mine" => new Wish.PushMine(),
        _ => new Wish.PullTheirs(),
    };
    // The answer to the push or pull is only known once the notes about the open choice were compared with the files.
    for (var attempt = 0; wish is not null; attempt++)
    {
        if (await client.Ask(world, wish) is not { } no) break;
        if (args[0] is not ("use-mine" or "use-theirs") || attempt == 25) throw new Stop(no.ToString());
        await Task.Delay(200, stop.Token);
    }

    // Everything typed is a command for this save.
    using var typing = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
    _ = Task.Run(async () =>
    {
        while (await Console.In.ReadLineAsync(typing.Token) is { } line)
        {
            Wish? typed = line.Trim() switch
            {
                "stop" => new Wish.HandBack(),
                "keep" => new Wish.KeepHosting(),
                "mine" => new Wish.PushMine(),
                "theirs" => new Wish.PullTheirs(),
                "ok" => Now().Question == Question.StopFollowing ? new Wish.StopFollowing() : new Wish.ItIsAnotherWorld(),
                "yes" => Now().Question == Question.PlaceInOlderGame ? new Wish.PlaceInOlderGame()
                    : Now().Question == Question.OfferLibraryCopy ? new Wish.UploadLibraryCopy() : new Wish.ItIsTheSharedWorld(),
                "no" => Now().Question == Question.OfferLibraryCopy ? new Wish.ForgetLibraryCopy() : new Wish.ItIsAnotherWorld(),
                _ => null,
            };
            var problem = typed is null ? "Known words: stop, keep, mine, theirs, yes, no, ok" : (await client.Ask(world, typed))?.ToString();
            if (problem is not null) Console.WriteLine(problem);
        }
    }, typing.Token);

    await Task.Delay(300, stop.Token);
    while (Now() is var now && (now.IsMine || now.HasUnsentSave || now.Phase is not (Phase.Idle or Phase.NeedsDecision))) await Task.Delay(200, stop.Token);
    await typing.CancelAsync();
    return Now().Phase == Phase.NeedsDecision ? 3 : 0;
}

ClientFolder Open()
{
    try
    {
        return new(Environment.GetEnvironmentVariable("CREWTORCH_DATA") ?? ClientFolder.Default);
    }
    catch (IOException)
    {
        throw new Stop("Crewtorch is already running.");
    }
}

// For tests, which use their own game.
IReadOnlyList<Game> Games() => Environment.GetEnvironmentVariable("CREWTORCH_GAMES") is { } file ? Game.Load(File.OpenRead(file)) : Game.All;
Game? FindGame(string id) => Games().FirstOrDefault(g => g.Id == id);

async Task<Group> FindGroup(ServerApi api, string name) =>
    Single((await api.Groups(stop.Token)).Where(g => g.Id.ToString() == name || string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)), "crew", name);

async Task<World> FindWorld(ServerApi api, string name)
{
    var all = new List<World>();
    foreach (var group in await api.Groups(stop.Token)) all.AddRange(await api.Worlds(group.Id, stop.Token));
    return Single(all.Where(w => w.Id.ToString() == name || string.Equals(w.Name, name, StringComparison.OrdinalIgnoreCase)), "save", name);
}

static T Single<T>(IEnumerable<T> found, string what, string name) => found.Take(2).ToList() switch
{
    [var one] => one,
    [] => throw new Stop($"There is no {what} \"{name}\"."),
    _ => throw new Stop($"More than one {what} is called \"{name}\". Use the ID."),
};

static string Name(Player player) => player.DisplayName ?? player.SteamId;

sealed class Stop(string message) : Exception(message);

/// <summary>Writes a line whenever something changes that a person wants to know.</summary>
sealed class Printer
{
    readonly Lock gate = new();
    readonly Dictionary<Guid, string> last = [];
    bool? online;

    public void Print(ClientState state)
    {
        lock (gate)
        {
            if (online != state.IsOnline && (state.IsOnline || online is not null || state.Problem is not null))
                Console.WriteLine(state.IsOnline ? "Connected." : state.Problem?.ToString() ?? "Not connected.");
            online = state.IsOnline;
            foreach (var world in state.Worlds.Values.Where(w => w.IsMine || w.HasUnsentSave || w.Message is not null || w.Phase != Phase.Idle || last.ContainsKey(w.WorldId)))
            {
                var choice = world.Question switch
                {
                    Question.PushOrPull => " Type mine or theirs.",
                    Question.IsItTheSharedWorld => " Is it still the shared save? Type yes or no.",
                    Question.ContinueWithLastSave => " Type ok to go on with the last complete save. The broken file stays in the game folder.",
                    Question.StopFollowing => " Type ok to stop sharing. The save stays in the game folder of this PC.",
                    Question.PlaceInOlderGame => "It was saved by a newer version of the game. Update the game, or type yes to go on anyway.",
                    Question.OfferLibraryCopy => "The server does not know your last save. Type yes to upload it, or no.",
                    _ => "",
                };
                var line = $"{world.World?.Name ?? world.WorldId.ToString()}: {world.Phase}. {world.Message}{choice} {(world.Phase == Phase.Ready ? world.Hint : "")}".Trim();
                if (last.GetValueOrDefault(world.WorldId) == line) continue;
                last[world.WorldId] = line;
                Console.WriteLine(line);
            }
        }
    }
}

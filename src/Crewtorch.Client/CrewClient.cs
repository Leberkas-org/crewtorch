using System.Collections.Immutable;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Akka.Actor;
using Akka.Configuration;
using Akka.Streams;
using Crewtorch.Client.Files;
using Crewtorch.Client.Server;
using Crewtorch.Client.Worlds;
using Crewtorch.Core;
using Crewtorch.Games;
using Crewtorch.Protocol;

namespace Crewtorch.Client;

/// <param name="Token">Encrypted for the Windows user.</param>
public sealed record Account(string Server, string SteamId, string Token);

/// <param name="Language">"en" or "de", or null for the language of Windows.</param>
/// <param name="Theme">"light" or "dark", or null for the look of Windows.</param>
public sealed record Settings(bool UploadOnlyAtEnd = false, string? Language = null, bool TellWhenHosting = true, bool TellWhenFree = false, string? Theme = null);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, WriteIndented = true)]
[JsonSerializable(typeof(Account))]
[JsonSerializable(typeof(Settings))]
sealed partial class ClientJson : JsonSerializerContext;

/// <summary>The folder where the app keeps its notes and copies. Only one app can use it at a time.</summary>
public sealed class ClientFolder : IDisposable
{
    readonly FileStream claim;
    readonly JsonFile<Account> account;
    readonly JsonFile<Settings> settings;

    /// <exception cref="IOException">Another app is using the folder.</exception>
    public ClientFolder(string root)
    {
        Root = Directory.CreateDirectory(root).FullName;
        claim = new(Path.Combine(root, "in-use"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        account = new(Path.Combine(root, "account.json"), ClientJson.Default.Account);
        settings = new(Path.Combine(root, "settings.json"), ClientJson.Default.Settings);
    }

    /// <summary>Not in the folder of the installed app, because uninstalling removes that one.</summary>
    public static string Default => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrewtorchData");

    public string Root { get; }

    /// <summary>Notes describe files in the game folder of one Steam account, so no other account may use them.</summary>
    public AccountFolder For(Uri server, SteamId player) =>
        new(Path.Combine(Root, "worlds", $"{server.IdnHost.Replace(':', '-')}_{server.Port}_{player.Value}"));

    public Settings Settings
    {
        get => settings.Read() ?? new();
        set => settings.Write(value);
    }

    [SupportedOSPlatform("windows")]
    public (Uri Server, SteamId Player, string Token)? SignedIn()
    {
        if (account.Read() is not { } saved) return null;
        try
        {
            var token = ProtectedData.Unprotect(Convert.FromBase64String(saved.Token), null, DataProtectionScope.CurrentUser);
            return (new(saved.Server), new(ulong.Parse(saved.SteamId, System.Globalization.CultureInfo.InvariantCulture)), Encoding.UTF8.GetString(token));
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return null; // Copied from another PC or Windows user.
        }
    }

    [SupportedOSPlatform("windows")]
    public void Remember(Uri server, SignedIn signedIn) => account.Write(new(server.ToString(), signedIn.SteamId,
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(signedIn.Token), null, DataProtectionScope.CurrentUser))));

    public void ForgetAccount()
    {
        SaveFiles.Forget(account.Path);
        SaveFiles.Forget(account.Path + ".bak");
    }

    public void Dispose() => claim.Dispose();
}

/// <summary>The notes and copies of one player on one server.</summary>
public sealed class AccountFolder(string root)
{
    public string WorldFolder(Guid world) => Path.Combine(root, world.ToString());

    public IEnumerable<Guid> Worlds() => !Directory.Exists(root) ? [] : Directory.EnumerateDirectories(root)
        .Select(f => Guid.TryParse(Path.GetFileName(f), out var world) ? world : (Guid?)null).OfType<Guid>().ToList();

    /// <summary>The pictures of the players in the crews.</summary>
    public string PictureFolder => Path.Combine(root, "pictures");

    JsonFile<LiveMessage> LastKnownFile => new(Path.Combine(root, "last-known.json"), ProtocolJson.Default.LiveMessage);

    /// <summary>What the server showed last, for showing names without a connection. Nothing may be decided with it.</summary>
    public Snapshot? LastKnown
    {
        get
        {
            try { return LastKnownFile.Read() as Snapshot; }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException) { return null; }
        }
        set
        {
            try { if (value is not null) LastKnownFile.Write(value); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // Only names are missing next time.
        }
    }

    /// <summary>A world is hosted here or a transfer is not finished. Notes that cannot be read count as well.</summary>
    public bool IsWorking => Worlds().Any(world =>
    {
        try { return Read(world) is { IsWorking: true }; }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException) { return true; }
    });

    /// <returns>Null when there are none.</returns>
    /// <exception cref="InvalidDataException">They are damaged. Nothing of that world may be touched.</exception>
    /// <exception cref="IOException">Another program is using them right now.</exception>
    public Notes? Read(Guid world) => SharedWorldActor.NotesIn(WorldFolder(world)).Read();
}

/// <summary>Everything the player sees. A new one is made for every change.</summary>
public sealed record ClientState(
    bool IsOnline, Sentence? Problem, ImmutableList<Group> Groups, ImmutableDictionary<Guid, WorldStatus> Worlds, bool HasSnapshot = false)
{
    public static readonly ClientState Start = new(false, null, [], ImmutableDictionary<Guid, WorldStatus>.Empty);
}

/// <summary>The connection to one server and the shared worlds of one player.</summary>
public sealed class CrewClient : IAsyncDisposable
{
    readonly ActorSystem system;
    readonly IActorRef server;
    readonly CancellationTokenSource stopping = new();
    readonly Task line;
    readonly Func<Game, IGameWatch> watchFor;
    readonly AccountFolder notes;
    readonly TimeProvider clock;
    ClientState state = ClientState.Start;

    public CrewClient(ClientFolder folder, ServerApi api, SteamId player, TimeProvider? clock = null, Func<Game, IGameWatch>? watch = null,
        Func<string, Game?>? games = null, SaveFiles? files = null, Func<Uri, CancellationToken, Task<System.Net.WebSockets.WebSocket>>? connector = null, TimeSpan? lookEvery = null)
    {
        (Api, Player) = (api, player);
        var time = this.clock = clock ?? TimeProvider.System;
        system = ActorSystem.Create("crewtorch", ConfigurationFactory.ParseString("akka { loglevel = WARNING, stdout-loglevel = WARNING, coordinated-shutdown.run-by-clr-shutdown-hook = off }"));
        watchFor = watch ?? (game => new GameWatch(game, time));
        notes = folder.For(api.Server, player);
        var worlds = notes;
        LiveLine? live = null;
        var parts = new ServerParts(api, player, new Transfers(system.Materializer()), files ?? new(), time,
            watchFor, games ?? Game.Find, message => live!.Send(message), Publish, lookEvery ?? TimeSpan.FromSeconds(1));
        server = system.ActorOf(Props.Create(() => new ServerActor(worlds, () => folder.Settings.UploadOnlyAtEnd, parts)), "server");
        live = new(api, message => server.Tell(message), (online, why) => server.Tell(new ServerActor.Line(online, why)), time) { Connector = connector };
        line = live.Run(stopping.Token);
    }

    public ServerApi Api { get; }
    public SteamId Player { get; }
    public ClientState State => Volatile.Read(ref state);

    /// <summary>What the notes on the disk say. They are written before anything else happens.</summary>
    public bool IsWorking => notes.IsWorking;

    /// <summary>Raised on any thread.</summary>
    public event Action<ClientState>? Changed;

    void Publish(ClientState next)
    {
        Volatile.Write(ref state, next);
        Changed?.Invoke(next);
    }

    /// <returns>Null, or why it is not possible.</returns>
    public async Task<Sentence?> Ask(Guid world, Wish wish) =>
        (await server.Ask<SharedWorldActor.Answer>(new ServerActor.ForWorld(world, new SharedWorldActor.Ask(wish)), TimeSpan.FromSeconds(30))).Problem;

    /// <summary>The saves the player can share. Those the app has placed are shared already.</summary>
    /// <returns>Null when the save folder does not exist.</returns>
    public ImmutableList<FoundSave>? FindOwnSaves(Game game)
    {
        var placed = notes.Worlds().Select(TryRead).OfType<Notes>().Where(n => n.Game == game.Id)
            .SelectMany(n => new[] { n.Placed?.FileName, n.SlotName }).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        return game.FindSaves(Player)?.RemoveAll(s => placed.Contains(s.FileName));

        Notes? TryRead(Guid world)
        {
            try { return notes.Read(world); }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException) { return null; }
        }
    }

    /// <summary>Uploads a copy of a private save as a new shared world. The original stays where it is.</summary>
    public async Task<World> AddWorld(Guid group, string name, Game game, FoundSave save, Action<double> progress, CancellationToken stop)
    {
        var copy = Path.Combine(Path.GetTempPath(), $"crewtorch-{Guid.NewGuid():N}.save");
        try
        {
            // The game may be saving right now.
            var saves = GameSaves.Of(game, Player, new());
            var before = saves.StampOf(save.Path);
            await Task.Delay(saves.Settled, clock, stop);
            if (saves.StampOf(save.Path) != before || saves.CopyUnchanged(save.Path, copy) is null || game.Read(copy) is not { } info)
                throw new UnexpectedFileException(new(Say.SaveIsChanging));
            var entry = Transfers.Describe(copy, game.Rules.SharedFileName(info));
            await new Transfers(system.Materializer()).Upload(Api, group, copy, entry, progress, stop);
            var build = watchFor(game).InstalledBuild ?? "";
            return await Api.AddWorld(group, new(Guid.NewGuid(), Guid.NewGuid(), name, game.Id,
                new(Guid.NewGuid(), Guid.NewGuid(), build, [entry], Progress: info.Progress)), stop);
        }
        finally
        {
            SaveFiles.Forget(copy);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await stopping.CancelAsync();
        await line;
        await system.Terminate();
        stopping.Dispose();
    }
}

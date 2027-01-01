using System.Collections.Immutable;
using Avalonia.Media;
using Crewtorch.Client.Worlds;
using Crewtorch.Core;
using Crewtorch.Games;
using Crewtorch.Protocol;

namespace Crewtorch.Desktop.Models;

/// <summary>One friend in the row of the crew. The host holds the torch, and it is grey while the host is offline.</summary>
public sealed record Mate(string Initial, string Name, bool HoldsTorch, bool IsGone, IBrush Color, string? Picture)
{
    public static string InitialOf(string name) => char.ConvertFromUtf32(char.ConvertToUtf32(name.PadRight(2), 0)).ToUpperInvariant();
}

/// <summary>One shared save. The same model is used on the overview and on its own page.</summary>
public sealed class WorldModel : PageModel
{
    readonly AppModel app;
    bool wasPlaying;

    public WorldModel(AppModel app, WorldStatus status)
    {
        this.app = app;
        Id = status.WorldId;
        Status = status;
        Open = new("", () => app.OpenWorld(this));
        Update(status);
    }

    public Guid Id { get; }
    public WorldStatus Status { get; private set; }
    public Face Face { get; private set; } = new("", "");
    public ImmutableList<Mate> Crew { get; private set; } = [];
    public ActModel? Main { get; private set; }
    public ActModel? Second { get; private set; }

    /// <summary>The page of this save.</summary>
    public ActModel Open { get; }

    /// <summary>Without a connection it is what the server showed last.</summary>
    public World? World => Status.World ?? app.LastKnownWorld(Id);
    public Game? Game => World is { } world ? app.Games.FirstOrDefault(g => g.Id == world.Game) : null;
    public string GameName => Game?.Name ?? World?.Game ?? "";
    public string Name => World?.Name ?? app.Texts["aSave"];
    public string Title => Face.Title;
    public string Text => Face.Text;
    public string? Why => Face.Why;
    public string Note => Why ?? LastPlayed;
    public double Progress => (Face.Progress ?? 0) * 100;
    public bool HasProgress => Face.Progress is not null;
    public string LastPlayed => World is { } world ? app.Texts["lastPlayed", Face.NameOf(world.LastPlayedBy), app.Texts.When(world.LastPlayedAt, app.Now)] : "";
    public string? CrewName => app.State.Groups.Count > 1 ? Group?.Name : null;
    public Group? Group => app.State.Groups.Find(g => g.Id == Status.GroupId);

    public string? Played(Protocol.Version version) => version.Progress is { } progress && Game is { } game ? app.Texts.Played(game.Rules.Played(progress)) : null;

    /// <returns>True when the player has just closed the game and everything is uploaded.</returns>
    public bool Update(WorldStatus status)
    {
        Status = status;
        if (status.Phase == Phase.Playing) wasPlaying = true;
        var isDone = wasPlaying && status is { Phase: Phase.Ready, IsMine: true };
        if (isDone || !status.IsMine) wasPlaying = false;
        Refresh();
        return isDone;
    }

    public override void Refresh()
    {
        var hosting = World?.Hosting;
        var hasPlayed = Status.IsMine && hosting is not null && World!.Head.CreatedAt > hosting.StartedAt;
        var face = Face.Of(Status, app.Player, Group?.Members.Exists(m => m.IsAdmin && m.Player.SteamId == app.PlayerText) == true,
            app.State.IsOnline, Game is not null || World is null, hasPlayed, app.Texts, app.Now);
        var host = hosting?.Host.SteamId;
        var colors = Group is { } group ? FaceColors.Of(group) : [];
        ImmutableList<Mate> crew = [.. (Group?.Members ?? []).Select(m => Face.NameOf(m.Player) is var name
            ? new Mate(Mate.InitialOf(name), name, m.Player.SteamId == host, hosting?.Activity == HostActivity.Offline, colors[m.Player.SteamId], app.PictureOf(m.Player)) : null!)];
        // Buttons are only made again when they change, so that the one under the keyboard focus stays.
        if (face.Main != Face.Main || face.IsPossible != Face.IsPossible || Main is null) Main = Button(face.Main, Look.Main, face.IsPossible);
        if (face.Second != Face.Second) Second = Button(face.Second, Look.Normal, true);
        if (!crew.SequenceEqual(Crew)) Crew = crew;
        Face = face;
        ShowAll();
    }

    /// <summary>After a change of the language or of the installed games.</summary>
    public void Rebuild()
    {
        (Main, Second) = (null, null);
        Face = new("", "");
        Refresh();
    }

    ActModel? Button(Act act, Look look, bool isPossible)
    {
        var t = app.Texts;
        return act switch
        {
            Act.Host => new(t["host"], () => app.Answer(this, new Wish.Host()), look, isPossible),
            Act.StopHosting => new(t["stopHosting"], () => app.Ask(Questions.StopHosting(app, this)), look, isPossible),
            Act.KeepHosting => new(t["keep"], () => app.Answer(this, new Wish.KeepHosting()), look, isPossible),
            Act.Cancel => new(t["cancel"], () => app.Answer(this, new Wish.HandBack()), Look.Normal, isPossible),
            Act.TakeOver => new(t["takeOver"], () => app.Ask(Questions.TakeOver(app, this)), look, isPossible),
            Act.Decide => new(t["decide"], () => app.AskToDecide(this), look, isPossible),
            Act.Update => new(t["update"], () => app.FindUpdate(tell: true), look, isPossible),
            Act.StartGame when Game is { } game => app.Pc.IsInstalled(game.SteamAppId)
                ? new(t["startGame", game.Name], () => app.Pc.Open(new($"steam://rungameid/{game.SteamAppId}")), look, isPossible)
                : new(t["openStore", game.Name], () => app.Pc.Open(new($"steam://store/{game.SteamAppId}")), look, isPossible),
            _ => null,
        };
    }
}

/// <param name="Icon">A picture file, or null to show the first letter.</param>
public sealed record GameGroup(string Name, string? Icon, string Note, ImmutableList<WorldModel> Worlds)
{
    public string Letter => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
}

public sealed class OverviewModel(AppModel app) : PageModel
{
    public ImmutableList<GameGroup> Games { get; private set; } = [];
    public bool HasCrew => !app.State.Groups.IsEmpty;
    public bool IsLoading => !app.State.HasSnapshot && Games.IsEmpty;
    public bool IsEmpty => !IsLoading && HasCrew && Games.IsEmpty;
    public bool NeedsCrew => !IsLoading && !HasCrew && Games.IsEmpty;
    public bool HasWorlds => !Games.IsEmpty;
    public JoinModel Join { get; } = new(app);
    public ActModel Share { get; } = new(app.Texts["shareSave"], () => app.Go(new ShareModel(app)));
    public ActModel ShareFirst { get; } = new(app.Texts["shareSave"], () => app.Go(new ShareModel(app)), Look.Main);

    public override void Refresh()
    {
        ImmutableList<GameGroup> games = [.. app.Worlds.GroupBy(w => w.World?.Game ?? "").Select(g =>
        {
            var game = app.Games.FirstOrDefault(x => x.Id == g.Key);
            return new GameGroup(game?.Name ?? g.Key, game is null ? null : app.Pc.IconFile(game.SteamAppId),
                game is null ? "" : app.Texts[app.Pc.IsInstalled(game.SteamAppId) ? "installed" : "notInstalled"], [.. g.OrderBy(w => w.Name, StringComparer.CurrentCultureIgnoreCase)]);
        }).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)];
        // The same list again would only throw away the buttons and the keyboard focus.
        if (games.Count != Games.Count || games.Zip(Games).Any(p => p.First with { Worlds = [] } != p.Second with { Worlds = [] } || !p.First.Worlds.SequenceEqual(p.Second.Worlds))) Games = games;
        if (NeedsCrew) Join.Refresh();
        ShowAll();
    }
}

public sealed record VersionRow(string When, string By, string Played, string Size, string Kind, IReadOnlyList<ActModel> Acts);

/// <summary>The page of one save with its history.</summary>
public sealed class WorldPageModel : PageModel
{
    readonly AppModel app;
    World? loadedFor;
    bool isLoading, loadAgain;

    public WorldPageModel(AppModel app, WorldModel world)
    {
        (this.app, World) = (app, world);
        NewName = world.Name;
        Back = new(app.Texts["back"], () => app.Go(app.Overview));
        Rename = new(app.Texts["rename"], () => { IsRenaming = true; NewName = World.Name; ShowAll(); });
        SaveName = new(app.Texts["saveName"], async () =>
        {
            if (World.World is not { } shared) return;
            if (await app.Try(() => app.Client!.Api.Rename(shared.GroupId, shared.Id, NewName.Trim()))) CloseName();
        }, Look.Main);
        CancelName = new(app.Texts["cancel"], CloseName);
        Refresh();
    }

    public WorldModel World { get; }
    public string? Icon => World.Game is { } game ? app.Pc.IconFile(game.SteamAppId) : null;
    public string Letter => World.GameName.Length > 0 ? World.GameName[..1].ToUpperInvariant() : "?";
    public ImmutableList<VersionRow> History { get; private set; } = [];
    public bool IsRenaming { get; private set; }
    public string NewName { get; set; }
    public ActModel Back { get; }
    public ActModel Rename { get; }
    public ActModel SaveName { get; }
    public ActModel CancelName { get; }

    void CloseName()
    {
        IsRenaming = false;
        ShowAll();
    }

    public override void Refresh()
    {
        if (World.World is { } shared && !ReferenceEquals(shared, loadedFor) && app.State.IsOnline) _ = Load();
        ShowAll();
    }

    public async Task Load()
    {
        if (isLoading) { loadAgain = true; return; }
        isLoading = true;
        try
        {
            do
            {
                loadAgain = false;
                if (World.World is not { } shared || app.Client is not { } client) return;
                loadedFor = shared;
                // Without an answer the old list stays. The next change of the save brings a new one.
                if (await app.Quietly(() => client.Api.Versions(shared.GroupId, shared.Id)) is { } versions) History = Rows(versions, shared);
            } while (loadAgain);
        }
        finally
        {
            isLoading = false;
        }
        ShowAll();
    }

    ImmutableList<VersionRow> Rows(ImmutableList<Protocol.Version> versions, World shared)
    {
        var (t, api, group, id) = (app.Texts, app.Client!.Api, shared.GroupId, shared.Id);
        var isAdmin = World.Group?.Members.Exists(m => m.IsAdmin && m.Player.SteamId == app.PlayerText) == true;
        return [.. versions.Select(v =>
        {
            var (isHead, when, by) = (v.Id == shared.Head.Id, t.When(v.CreatedAt, app.Now), Face.NameOf(v.Author));
            var acts = new List<ActModel>();
            if (!isHead)
                acts.Add(new(t["restore"], () => app.Ask(Questions.Confirm(app, t["qRestore", when], t["qRestoreText", t.When(shared.Head.CreatedAt, app.Now)], t["restore"],
                    async () => { await api.Restore(group, id, v.Id, new(Guid.NewGuid(), shared.Head.Id, Guid.NewGuid())); await Load(); }, Look.Main))));
            acts.Add(new(t[v.Pinned ? "unpin" : "pin"], () => app.Try(async () => { await api.SetPinned(group, id, v.Id, new(Guid.NewGuid(), !v.Pinned)); await Load(); })));
            if (isAdmin && !isHead)
                acts.Add(new(t["delete"], () => app.Ask(Questions.Confirm(app, t["qDelete"], t["qDeleteText", by, when], t["delete"],
                    async () => { await api.DeleteVersion(group, id, v.Id, new(Guid.NewGuid())); await Load(); })), Look.Danger));
            var kind = string.Join(", ", new[]
            {
                isHead ? t["current"] : null, v.Kind == VersionKind.SideCopy ? t["notContinued"] : v.Kind == VersionKind.Restored ? t["restored"] : null, v.Pinned ? t["pinned"] : null,
            }.OfType<string>());
            return new VersionRow(when, by, World.Played(v) ?? "", t.Size(v.Files.Sum(f => f.Size)), kind, acts);
        })];
    }
}

using System.Collections.Immutable;
using System.Globalization;
using Crewtorch.Client;
using Crewtorch.Client.Server;
using Crewtorch.Core;
using Crewtorch.Games;
using Crewtorch.Protocol;

namespace Crewtorch.Desktop.Models;

/// <summary>What a player can type to find a server: an invite link or an address.</summary>
public sealed record ServerLink(Uri Server, string? Invite)
{
    /// <returns>The link, or the key of the text that says what is wrong.</returns>
    public static (ServerLink? Link, string? Wrong) Read(string typed)
    {
        typed = typed.Trim();
        if (!typed.Contains("://", StringComparison.Ordinal)) typed = "https://" + typed;
        if (!Uri.TryCreate(typed, UriKind.Absolute, out var address) || address.Host.Length == 0 || address.Scheme is not ("https" or "http") || address.UserInfo.Length > 0) return (null, "badAddress");
        if (address.Scheme == "http" && !address.IsLoopback) return (null, "needsHttps");
        var code = address.Fragment.TrimStart('#');
        return (new(new(address.GetLeftPart(UriPartial.Authority)), code.Length > 0 ? code : null), null);
    }
}

/// <summary>Before the first page: which server, who is it, and what is the name.</summary>
public sealed class SignInModel : PageModel
{
    readonly AppModel app;
    CancellationTokenSource? waiting;
    Uri? page;
    string? invite;

    public SignInModel(AppModel app, string address = "")
    {
        this.app = app;
        Address = address;
        var t = app.Texts;
        SignIn = new(t["steam"], () => { _ = Run(); }, Look.Main);
        Again = new(t["again"], () => { if (page is not null) app.Pc.Open(page); });
        Cancel = new(t["cancel"], () => waiting?.Cancel());
        SaveName = new(t["continue"], async () =>
        {
            if (await app.Try(() => app.Client!.Api.SetName(Name.Trim()))) await Finish();
        }, Look.Main);
    }

    public string Address { get; set; }
    public string Name { get; set; } = "";
    public string? Wrong { get; private set; }
    public bool AsksAddress => !IsWaiting && !AsksName;
    public bool IsWaiting { get; private set; }
    public bool AsksName { get; private set; }
    public ActModel SignIn { get; }
    public ActModel Again { get; }
    public ActModel Cancel { get; }
    public ActModel SaveName { get; }

    public async Task Run()
    {
        var (link, wrong) = ServerLink.Read(Address);
        Wrong = wrong is null ? null : app.Texts[wrong];
        ShowAll();
        if (link is null || IsWaiting) return;
        (IsWaiting, invite) = (true, link.Invite);
        ShowAll();
        using var stop = waiting = new();
        try
        {
            using var api = app.Connect(link.Server, null);
            await api.Info(stop.Token);
            var signedIn = await SteamSignIn.Run(api, app.Pc.Name, at => { page = at; app.Pc.Open(at); }, stop.Token);
            app.SignedIn(link.Server, signedIn);
            IsWaiting = false;
            if (signedIn.DisplayName is not null) await Finish();
            else AsksName = true;
        }
        catch (OperationCanceledException)
        {
            if (!stop.IsCancellationRequested) Wrong = app.Texts["tookTooLong"];
        }
        catch (Exception e) when (AppModel.Explain(e) is { } sentence)
        {
            Wrong = app.Texts.Say(sentence);
        }
        finally
        {
            (IsWaiting, waiting) = (false, null);
            ShowAll();
        }
    }

    async Task Finish()
    {
        if (invite is { } code) await app.Try(() => app.Client!.Api.UseInvite(code));
        app.Go(app.Overview);
    }
}

/// <summary>Join a crew or create one.</summary>
public sealed class JoinModel : PageModel
{
    public JoinModel(AppModel app)
    {
        Join = new(app.Texts["join"], () => app.Try(async () =>
        {
            // Only the code counts. It belongs to the server the player is signed in to.
            await app.Client!.Api.UseInvite(Link.Trim()[(Link.Trim().LastIndexOf('#') + 1)..]);
            Link = "";
            ShowAll();
        }));
        Create = new(app.Texts["createCrew"], () => app.Try(async () =>
        {
            await app.Client!.Api.CreateGroup(Name.Trim());
            Name = "";
            ShowAll();
        }));
        _ = FindRights(app);
    }

    /// <summary>Many servers let only their owner create crews.</summary>
    public bool CanCreate { get; private set; }

    async Task FindRights(AppModel app)
    {
        if (app.Client is not { } client || await app.Quietly(() => client.Api.Me()) is not { CanCreateGroups: true }) return;
        CanCreate = true;
        ShowAll();
    }

    public string Link { get; set; } = "";
    public string Name { get; set; } = "";
    public ActModel Join { get; }
    public ActModel Create { get; }
}

public sealed record SaveRow(FoundSave Save, string Name, string When, string Size);

/// <summary>Share a copy of a private save.</summary>
public sealed class ShareModel : PageModel
{
    readonly AppModel app;
    Game? game;
    SaveRow? selected;
    string lastSuggestion = "";

    public ShareModel(AppModel app)
    {
        this.app = app;
        Games = app.Games;
        Crews = app.State.Groups;
        Crew = Crews.FirstOrDefault();
        Cancel = new(app.Texts["cancel"], () => app.Go(app.Overview));
        Share = new(app.Texts["share"], Run, Look.Main);
        Game = Games.FirstOrDefault(g => app.Client?.FindOwnSaves(g) is { IsEmpty: false }) ?? Games.FirstOrDefault();
    }

    public IReadOnlyList<Game> Games { get; }
    public ImmutableList<Group> Crews { get; }
    public bool HasManyCrews => Crews.Count > 1;
    public Group? Crew { get; set; }
    public ImmutableList<SaveRow> Saves { get; private set; } = [];
    public bool HasNoSaves => Saves.IsEmpty;
    public string Name { get; set; } = "";
    public double Progress { get; private set; }
    public bool IsSharing { get; private set; }
    public bool CanShare => !IsSharing && Selected is not null && Crew is not null;
    public ActModel Share { get; }
    public ActModel Cancel { get; }

    public Game? Game
    {
        get => game;
        set
        {
            if (value is null || value == game) return;
            game = value;
            Saves = [.. (app.Client?.FindOwnSaves(value) ?? []).OrderByDescending(s => s.SavedAt)
                .Select(s => new SaveRow(s, s.Info.Title, app.Texts.When(s.SavedAt, app.Now), app.Texts.Size(s.Size)))];
            selected = null;
            Selected = Saves.FirstOrDefault();
            ShowAll();
        }
    }

    public SaveRow? Selected
    {
        get => selected;
        set
        {
            selected = value;
            if (value is not null && (Name.Length == 0 || Name == lastSuggestion)) Name = lastSuggestion = value.Name;
            ShowAll();
        }
    }

    async Task Run()
    {
        if (!CanShare) return;
        IsSharing = app.IsSharing = true;
        ShowAll();
        var isDone = await app.Try(() => app.Client!.AddWorld(Crew!.Id, Name.Trim(), Game!, Selected!.Save, part => app.Post(() => { Progress = part * 100; ShowAll(); }), default));
        IsSharing = app.IsSharing = false;
        ShowAll();
        if (isDone && app.Page == this) app.Go(app.Overview);
    }
}

public sealed record MemberRow(string Name, string Role, IReadOnlyList<ActModel> Acts);

public sealed class CrewModel : PageModel
{
    readonly AppModel app;

    public CrewModel(AppModel app, Group group)
    {
        this.app = app;
        Id = group.Id;
        Invite = new(app.Texts["invite"], () => app.Try(async () =>
        {
            InviteLink = (await app.Client!.Api.Invite(Id)).Url;
            await app.Copy(InviteLink);
            ShowAll();
        }));
        Add = new(app.Texts["add"], () => app.Try(async () =>
        {
            await app.Client!.Api.AddMember(Id, SteamId.Trim());
            SteamId = "";
            ShowAll();
        }));
        Show(group);
    }

    public Guid Id { get; }
    public string Name { get; private set; } = "";
    public string Storage { get; private set; } = "";
    public bool IsAdmin { get; private set; }
    public ImmutableList<MemberRow> Members { get; private set; } = [];
    public string? InviteLink { get; private set; }
    public string SteamId { get; set; } = "";
    public ActModel Invite { get; }
    public ActModel Add { get; }

    public void Show(Group group)
    {
        var (t, api) = (app.Texts, app.Client!.Api);
        Name = group.Name;
        Storage = t["storage", t.Size(group.UsedBytes), t.Size(group.LimitBytes)];
        IsAdmin = group.Members.Exists(m => m.IsAdmin && m.Player.SteamId == app.PlayerText);
        Members = [.. group.Members.Select(m =>
        {
            var (name, isMe) = (Face.NameOf(m.Player), m.Player.SteamId == app.PlayerText);
            var acts = new List<ActModel>();
            if (isMe)
                acts.Add(new(t["leave"], () => app.Ask(Questions.Confirm(app, t["qLeave", group.Name], t["qLeaveText"], t["leave"], () => api.RemoveMember(Id, m.Player.SteamId)))));
            else if (IsAdmin)
            {
                acts.Add(new(t[m.IsAdmin ? "makeMember" : "makeAdmin"], () => app.Try(() => api.SetRole(Id, m.Player.SteamId, !m.IsAdmin))));
                acts.Add(new(t["remove"], () => app.Ask(Questions.Confirm(app, t["qRemove", name], t["qRemoveText", name], t["remove"], () => api.RemoveMember(Id, m.Player.SteamId))), Look.Danger));
            }
            return new MemberRow(isMe ? t["you", name] : name, t[m.IsAdmin ? "admin" : "member"], acts);
        })];
        ShowAll();
    }
}

public sealed class CrewsModel(AppModel app) : PageModel
{
    ImmutableList<Group> shown = [];

    public ImmutableList<CrewModel> Crews { get; private set; } = [];
    public JoinModel Join { get; } = new(app);

    public override void Refresh()
    {
        if (ReferenceEquals(shown, app.State.Groups)) return;
        shown = app.State.Groups;
        ImmutableList<CrewModel> crews = [.. shown.Select(g => Crews.Find(c => c.Id == g.Id) ?? new(app, g))];
        foreach (var (crew, group) in crews.Zip(shown)) crew.Show(group);
        if (!crews.SequenceEqual(Crews)) Crews = crews;
        ShowAll();
    }
}

public sealed record DeviceRow(string Name, string Note, ActModel Remove);

public sealed class SettingsModel : PageModel
{
    readonly AppModel app;

    public SettingsModel(AppModel app)
    {
        this.app = app;
        CheckUpdates = new(app.Texts["checkUpdates"], () => app.FindUpdate(tell: true));
        Source = Platform.Build.Source is { } source ? new(app.Texts["source"], () => app.Pc.Open(source)) : null;
        _ = LoadDevices();
    }

    Settings Now
    {
        get => app.Settings;
        set => app.Settings = value;
    }

    public IReadOnlyList<string> Languages { get; } = ["English", "Deutsch"];
    public int Language
    {
        get => app.Texts.Language == "de" ? 1 : 0;
        set { if (value >= 0 && value != Language) app.Speak(value == 1 ? "de" : "en"); }
    }

    public bool UploadEach { get => !Now.UploadOnlyAtEnd; set => Now = Now with { UploadOnlyAtEnd = !value }; }
    public bool UploadEnd { get => Now.UploadOnlyAtEnd; set => Now = Now with { UploadOnlyAtEnd = value }; }
    public bool TellWhenHosting { get => Now.TellWhenHosting; set => Now = Now with { TellWhenHosting = value }; }
    public bool TellWhenFree { get => Now.TellWhenFree; set => Now = Now with { TellWhenFree = value }; }
    public bool StartsWithWindows { get => app.Pc.StartsWithWindows; set => app.Pc.StartsWithWindows = value; }

    public ImmutableList<DeviceRow> Devices { get; private set; } = [];
    public string Version => app.Texts["version", Platform.Build.FullVersion ?? Platform.Build.Version];
    public ActModel CheckUpdates { get; }
    public ActModel? Source { get; }

    public async Task LoadDevices()
    {
        if (app.Client is not { } client || await app.Quietly(() => client.Api.Devices()) is not { } devices) return;
        var t = app.Texts;
        Devices = [.. devices.OrderByDescending(d => d.IsThisDevice).ThenByDescending(d => d.LastUsedAt).Select(d => new DeviceRow(d.Name, d.IsThisDevice ? t["thisPc"] : t.When(d.LastUsedAt, app.Now),
            d.IsThisDevice ? new(t["signOut"], app.AskToSignOut)
            : new(t["remove"], () => app.Try(async () => { await client.Api.RemoveDevice(d.Id); await LoadDevices(); }))))];
        ShowAll();
    }
}

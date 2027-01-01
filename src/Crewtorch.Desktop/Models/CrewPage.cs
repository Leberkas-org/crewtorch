using System.Collections.Immutable;
using Avalonia.Media;
using Crewtorch.Client;
using Crewtorch.Core;
using Crewtorch.Protocol;

namespace Crewtorch.Desktop.Models;

/// <summary>An entry of the side menu.</summary>
public sealed class CrewLink(AppModel app, Guid id) : PageModel
{
    public Guid Id => id;
    public string Name { get; private set; } = "";
    public bool IsHere { get; private set; }
    public ActModel Open { get; } = new("", () => app.Go(new CrewsModel(app, id)));

    public void Show(string name, bool isHere)
    {
        if ((name, isHere) == (Name, IsHere)) return;
        (Name, IsHere) = (name, isHere);
        ShowAll();
    }
}

/// <summary>Join a crew or create one.</summary>
/// <param name="showsCrew">Goes to the page of the crew afterwards.</param>
public sealed class JoinModel : PageModel
{
    readonly AppModel app;
    CrewClient? askedFor;

    public JoinModel(AppModel app, bool showsCrew = false)
    {
        this.app = app;
        Join = new(app.Texts["join"], async () =>
        {
            Group? crew = null;
            WrongName = null;
            // Only the code counts. It belongs to the server the player is signed in to.
            WrongLink = await app.WhyNot(async () => crew = await app.Client!.Api.UseInvite(Link.Trim()[(Link.Trim().LastIndexOf('#') + 1)..]));
            if (crew is not null) Link = "";
            Finish(crew);
        }, Look.Main);
        Create = new(app.Texts["createCrew"], async () =>
        {
            Group? crew = null;
            WrongLink = null;
            WrongName = await app.WhyNot(async () => crew = await app.Client!.Api.CreateGroup(Name.Trim()));
            if (crew is not null) Name = "";
            Finish(crew);
        });

        void Finish(Group? crew)
        {
            ShowAll();
            if (crew is null) return;
            app.CloseForm(this);
            if (showsCrew) app.Go(new CrewsModel(app, crew.Id));
        }
    }

    /// <summary>Many servers let only their owner create crews.</summary>
    public bool CanCreate { get; private set; }
    public string Hint => app.Texts[CanCreate ? "noCrewText" : "noCrewJoin"];

    public string Link { get; set; } = "";
    public string Name { get; set; } = "";
    public string? WrongLink { get; private set; }
    public string? WrongName { get; private set; }
    public ActModel Join { get; }
    public ActModel Create { get; }

    public override void Refresh()
    {
        if (app.Client is { } client && app.IsOnline && askedFor != client) _ = FindRights(client);
    }

    async Task FindRights(CrewClient client)
    {
        askedFor = client;
        var me = await app.Quietly(() => client.Api.Me());
        if (me is null) askedFor = null; // Asked again with the next change.
        CanCreate = me is { CanCreateGroups: true };
        ShowAll();
    }

    /// <summary>What was typed stays, but not what was wrong with it.</summary>
    public void Forgive()
    {
        (WrongLink, WrongName) = (null, null);
        ShowAll();
    }
}

/// <summary>A new link for one friend.</summary>
public sealed class InviteModel : PageModel
{
    public InviteModel(AppModel app, string link)
    {
        Link = link;
        Copy = new(app.Texts["copyLink"], async () =>
        {
            await app.Copy(link);
            _ = Confirm();
        }, Look.Main);
        // Not part of the command, which would disable the button for so long.
        async Task Confirm()
        {
            Copy!.Label = app.Texts["copied"];
            await Task.Delay(2000);
            Copy.Label = app.Texts["copyLink"];
        }
    }

    public string Link { get; }
    public ActModel Copy { get; }
}

public sealed class RenameCrewModel : PageModel
{
    public RenameCrewModel(AppModel app, Guid crew, string name)
    {
        Name = name;
        Save = new(app.Texts["saveName"], async () =>
        {
            Wrong = await app.WhyNot(() => app.Client!.Api.RenameGroup(crew, Name.Trim()));
            ShowAll();
            if (Wrong is null) app.CloseForm(this);
        }, Look.Main);
    }

    public string Name { get; set; }
    public string? Wrong { get; private set; }
    public ActModel Save { get; }
}

/// <param name="What">The save this member hosts or has played last.</param>
public sealed record MemberRow(string SteamId, string Initial, string Name, bool IsAdmin, bool HoldsTorch, bool IsGone, string? What, string More)
{
    public ImmutableList<ActModel> Acts { get; init; } = [];
    public bool HasActs => !Acts.IsEmpty;
    public IBrush? Color { get; init; }
    public string? Picture { get; init; }

    /// <param name="isOnline">Without a connection nobody knows who is hosting.</param>
    public static MemberRow Of(Member member, bool isMe, IEnumerable<World> saves, bool isOnline, Texts t, DateTimeOffset now)
    {
        var (id, name) = (member.Player.SteamId, Face.NameOf(member.Player));
        var hosted = isOnline ? saves.Where(w => w.Hosting?.Host.SteamId == id).MinBy(w => w.Name, StringComparer.CurrentCultureIgnoreCase) : null;
        var what = hosted is { Hosting: { } hosting }
            ? hosting.Activity == HostActivity.Offline ? t["hostsOffline", hosted.Name] : hosting.Players is > 1 and var players ? t["hostsWith", hosted.Name, players] : t["hosts", hosted.Name]
            : member.Player.DisplayName is null ? t["noNameYet"]
            : saves.Where(w => w.LastPlayedBy.SteamId == id).MaxBy(w => w.LastPlayedAt) is { } played ? t["playedLast", played.Name, t.When(played.LastPlayedAt, now)] : null;
        return new(id, Mate.InitialOf(name), isMe ? t["you", name] : name, member.IsAdmin, hosted is not null, hosted?.Hosting?.Activity == HostActivity.Offline, what, t["moreFor", name]);
    }
}

public sealed record StorageUse(long Used, long Limit, Texts Texts)
{
    public long Percent => Limit <= 0 ? 0 : Math.Min(100, Used * 100 / Limit);
    public bool IsAlmostFull => Percent >= 90;
    public string Text => Texts["storage", Texts.Size(Used), Texts.Size(Limit)];
}

public sealed class CrewModel : PageModel
{
    readonly AppModel app;
    Group? shown;
    (bool IsAdmin, bool IsOnlyAdmin)? actsFor;

    public CrewModel(AppModel app, Group group)
    {
        this.app = app;
        Id = group.Id;
        More = app.Texts["moreCrew"];
        Invite = new(app.Texts["invite"], () => app.Try(async () =>
        {
            // A link works only once, so an older one may already be used.
            var link = (await app.Client!.Api.Invite(Id)).Url;
            app.Ask(new(app.Texts["qInvite", Name], [app.Texts["inviteText"]], [new(app.Texts["close"], app.CloseQuestion)]) { Form = new InviteModel(app, link) });
        }), Look.Main);
        Show(group);
    }

    public Guid Id { get; }
    public string Name { get; private set; } = "";
    public string More { get; }
    public bool IsAdmin { get; private set; }
    public StorageUse Storage { get; private set; } = null!;
    public ImmutableList<MemberRow> Members { get; private set; } = [];
    public ActModel Invite { get; }
    public ImmutableList<ActModel> Acts { get; private set; } = [];

    /// <summary>The server sends this number only when the members or the name change.</summary>
    public void ShowStorage(Group group)
    {
        Storage = new(group.UsedBytes, group.LimitBytes, app.Texts);
        ShowAll();
    }

    public void Show(Group group)
    {
        if (!ReferenceEquals(shown, group)) ShowStorage(group);
        shown = group;
        Name = group.Name;
        IsAdmin = group.Members.Exists(m => m.IsAdmin && m.Player.SteamId == app.PlayerText);

        var saves = app.Worlds.Where(w => w.Status.GroupId == Id).Select(w => w.World).OfType<World>().ToList();
        var colors = FaceColors.Of(group);
        ImmutableList<MemberRow> members = [.. group.Members
            .Select(m => MemberRow.Of(m, m.Player.SteamId == app.PlayerText, saves, app.IsOnline, app.Texts, app.Now) with { Acts = ActsFor(m), Color = colors[m.Player.SteamId], Picture = app.PictureOf(m.Player) })
            .OrderByDescending(m => m.HoldsTorch)];
        // The same list again would only throw away the buttons and the keyboard focus.
        if (members.Count != Members.Count || members.Zip(Members).Any(p => p.First with { Acts = [] } != p.Second with { Acts = [] } || !p.First.Acts.Select(a => a.Label).SequenceEqual(p.Second.Acts.Select(a => a.Label)))) Members = members;

        var now = (IsAdmin, IsAdmin && group.Members.Count(m => m.IsAdmin) == 1);
        if (actsFor != now) Acts = OwnActs(now.Item2);
        actsFor = now;
        ShowAll();
    }

    ImmutableList<ActModel> ActsFor(Member member)
    {
        var (t, id, name) = (app.Texts, member.Player.SteamId, Face.NameOf(member.Player));
        if (id == app.PlayerText) return [];
        // Only an admin can add somebody, and whoever is in this crew needs no link for another one.
        var others = app.State.Groups.Where(g => g.Id != Id && g.Members.Exists(m => m.IsAdmin && m.Player.SteamId == app.PlayerText) && !g.Members.Exists(m => m.Player.SteamId == id))
            .Select(g => new ActModel(t["addTo", g.Name], () => app.Try(async () =>
            {
                await app.Client!.Api.AddMember(g.Id, id);
                app.Inform(t["addedTo", name, g.Name]);
            })));
        if (!IsAdmin) return [.. others];
        return
        [
            .. others,
            new(t[member.IsAdmin ? "makeMember" : "makeAdmin"], () => app.Try(() => app.Client!.Api.SetRole(Id, id, !member.IsAdmin))),
            new(t["remove"], () => app.Ask(Questions.Confirm(app, t["qRemove", name], t["qRemoveText", name], t["remove"], () => app.Client!.Api.RemoveMember(Id, id))), Look.Danger),
        ];
    }

    ImmutableList<ActModel> OwnActs(bool isOnlyAdmin)
    {
        var t = app.Texts;
        ActModel leave = new(t["leave"], () => app.Ask(Questions.Confirm(app, t["qLeave", Name], t["qLeaveText"], t["leave"], () => app.Client!.Api.RemoveMember(Id, app.PlayerText))), Look.Danger, !isOnlyAdmin)
        {
            Why = isOnlyAdmin ? t["whyStay"] : null,
        };
        if (!IsAdmin) return [leave];
        return [new(t["renameCrew"], () =>
        {
            var form = new RenameCrewModel(app, Id, Name);
            app.Ask(new(t["renameCrew"], [], [new(t["cancel"], app.CloseQuestion), form.Save]) { Form = form });
        }), leave];
    }
}

/// <summary>The page of one crew, or of a player without any.</summary>
public sealed class CrewsModel : PageModel
{
    readonly AppModel app;
    Guid? wanted;
    string? loadedFor;
    bool isLoading;

    /// <param name="wanted">May be a crew the server has not told about yet.</param>
    public CrewsModel(AppModel app, Guid? wanted = null)
    {
        (this.app, this.wanted) = (app, wanted);
        Join = new(app, showsCrew: true);
        Another = MakeAnother();
        Join.PropertyChanged += (_, _) =>
        {
            if (Another.Label == AnotherLabel) return;
            Another = MakeAnother();
            ShowAll();
        };
    }

    public CrewModel? Crew { get; private set; }
    public bool HasCrew => Crew is not null;
    public bool IsLoading => !HasCrew && !app.State.HasSnapshot;
    public bool NeedsCrew => !HasCrew && !IsLoading;
    public JoinModel Join { get; }
    public ActModel Another { get; private set; }

    string AnotherLabel => app.Texts[Join.CanCreate ? "anotherCrew" : "joinAnother"];

    ActModel MakeAnother() => new(AnotherLabel, () =>
    {
        Join.Forgive();
        app.Ask(new(AnotherLabel, [], [new(app.Texts["close"], app.CloseQuestion)]) { Form = Join });
    });

    public override void Refresh()
    {
        var groups = app.State.Groups;
        var group = groups.Find(g => g.Id == wanted);
        if (group is null)
        {
            // Until the wanted crew arrives the old one stays. When it is gone for good, the next one takes its place.
            if (wanted is null || wanted == Crew?.Id) wanted = groups.FirstOrDefault()?.Id;
            group = groups.Find(g => g.Id == Crew?.Id) ?? groups.FirstOrDefault();
        }
        if (group is null) Crew = null;
        else if (Crew?.Id != group.Id) Crew = new(app, group);
        else Crew.Show(group);
        Join.Refresh();
        if (app.IsOnline && !isLoading && Crew is not null && loadedFor != UploadsOf(Crew)) _ = LoadStorage();
        ShowAll();
    }

    /// <summary>Changes with every upload to a save of the crew.</summary>
    string UploadsOf(CrewModel crew) => crew.Id + string.Concat(app.Worlds.Where(w => w.Status.GroupId == crew.Id).Select(w => w.World?.Head.Id).Order());

    async Task LoadStorage()
    {
        isLoading = true;
        try
        {
            while (app.Client is { } client && Crew is { } crew && loadedFor != UploadsOf(crew))
            {
                var uploads = UploadsOf(crew);
                // Without an answer the last number stays, and the next change tries again.
                if (await app.Quietly(() => client.Api.Groups()) is not { } groups) return;
                loadedFor = uploads;
                if (groups.Find(g => g.Id == crew.Id) is { } group) crew.ShowStorage(group);
            }
        }
        finally { isLoading = false; }
    }
}

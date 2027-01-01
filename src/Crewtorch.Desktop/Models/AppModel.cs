using System.Collections.Immutable;
using System.Globalization;
using Crewtorch.Client;
using Crewtorch.Client.Files;
using Crewtorch.Client.Server;
using Crewtorch.Client.Worlds;
using Crewtorch.Core;
using Crewtorch.Desktop.Platform;
using Crewtorch.Games;
using Crewtorch.Protocol;

namespace Crewtorch.Desktop.Models;

/// <param name="Post">Runs something on the UI thread, later.</param>
/// <param name="Connect">Makes the connection to a server, with the token of this device or without one.</param>
public sealed record AppParts(
    ClientFolder Folder, IPc Pc, IUpdates Updates, IReadOnlyList<Game> Games, TimeProvider Clock, Action<Action> Post,
    Func<Uri, string?, ServerApi> Connect, Func<ServerApi, SteamId, CrewClient> Open);

/// <summary>
/// The whole app without its looks. Everything here runs on the UI thread. It shows the state of the client and passes on
/// what the player wants, but decides nothing about syncing itself.
/// </summary>
public sealed class AppModel : PageModel
{
    readonly AppParts parts;
    readonly Notifier notifier = new();
    readonly Queue<QuestionModel> questions = [];
    readonly Dictionary<Guid, WorldModel> worlds = [];
    ClientState last = ClientState.Start;
    Snapshot? lastKnown;
    Pictures? pictures;
    bool isLoadingPictures;
    int updating;
    Guid? shownCrew;
    string? readyUpdate;
    bool isLookingForUpdate, hasAskedForUpdate;

    public AppModel(AppParts parts)
    {
        this.parts = parts;
        Texts = Desktop.Texts.Current = Desktop.Texts.For(Settings.Language);
        Overview = new(this);
        Page = new SignInModel(this);
        MakeButtons();
        if (parts.Pc.SignedIn(parts.Folder) is not { } me) return;
        Start(me.Server, me.Player, me.Token);
        Page = Overview;
    }

    public IPc Pc => parts.Pc;
    public IReadOnlyList<Game> Games => parts.Games;
    public DateTimeOffset Now => parts.Clock.GetUtcNow();
    public Texts Texts { get; private set; }
    public CrewClient? Client { get; private set; }
    public ClientState State { get; private set; } = ClientState.Start;
    public SteamId Player { get; private set; }
    public string PlayerText => Player.Value.ToString(CultureInfo.InvariantCulture);
    public IEnumerable<WorldModel> Worlds => worlds.Values;
    public OverviewModel Overview { get; private set; }

    public PageModel Page { get; private set; }
    public QuestionModel? Question { get; private set; }
    public bool HasQuestion => Question is not null;

    /// <summary>What went wrong with the last click.</summary>
    public string? Notice { get; private set; }
    public ActModel CloseNotice { get; private set; } = null!;
    public ActModel ShowOverview { get; private set; } = null!;
    public ActModel ShowCrew { get; private set; } = null!;
    public ActModel ShowSettings { get; private set; } = null!;
    public ActModel SignInAgain { get; private set; } = null!;

    public bool HasRail => Page is not SignInModel;
    public bool IsOnOverview => Page is OverviewModel or WorldPageModel or ShareModel;
    public bool IsOnCrew => Page is CrewsModel && CrewLinks.IsEmpty;

    /// <summary>The crews in the side menu. A single crew needs no entry of its own.</summary>
    public ImmutableList<CrewLink> CrewLinks { get; private set; } = [];

    public bool IsOnSettings => Page is SettingsModel;
    public bool IsOnline => State.IsOnline;
    public bool NeedsSignIn => State.Problem?.Text == Say.SignInAgain;
    public string Network => State.IsOnline ? Texts["connected"] : NeedsSignIn ? Texts.Say(State.Problem!) : Texts["offline"];

    /// <summary>A private save is being uploaded as a new shared one.</summary>
    public bool IsSharing { get; set; }

    /// <summary>Raised on the UI thread.</summary>
    public event Action<Toast>? Tell;
    public event Action? LanguageChanged;
    public event Action? ThemeChanged;
    public event Action? ShowWindow;

    /// <summary>The app should end now.</summary>
    public event Action? Ended;

    /// <summary>Puts a text into the clipboard. Set by the window.</summary>
    public Func<string, Task> Copy { get; set; } = _ => Task.CompletedTask;

    public Settings Settings
    {
        get => parts.Folder.Settings;
        set => parts.Folder.Settings = value;
    }

    public void Post(Action action) => parts.Post(action);
    public ServerApi Connect(Uri server, string? token) => parts.Connect(server, token);

    void MakeButtons()
    {
        CloseNotice = new(Texts["close"], () => { Notice = null; ShowAll(); });
        ShowOverview = new(Texts["worlds"], () => Go(Overview));
        ShowCrew = new(Texts["crew"], () => Go(new CrewsModel(this, shownCrew)));
        ShowSettings = new(Texts["settings"], () => Go(new SettingsModel(this)));
        SignInAgain = new(Texts["steam"], async () =>
        {
            var server = Client?.Api.Server.ToString() ?? "";
            await Stop();
            Go(new SignInModel(this, server));
        });
    }

    void Start(Uri server, SteamId player, string token)
    {
        Player = player;
        lastKnown = parts.Folder.For(server, player).LastKnown;
        pictures = new(parts.Folder.For(server, player).PictureFolder);
        Client = parts.Open(parts.Connect(server, token), player);
        Client.Changed += OnChanged;
        TakeState();
    }

    async Task Stop()
    {
        if (Client is not { } client) return;
        client.Changed -= OnChanged;
        (Client, lastKnown, pictures) = (null, null, null);
        (State, last) = (ClientState.Start, ClientState.Start);
        worlds.Clear();
        (shownCrew, CrewLinks) = (null, []);
        questions.Clear();
        Question = null;
        await client.DisposeAsync();
        client.Api.Dispose();
    }

    public void SignedIn(Uri server, SignedIn signedIn)
    {
        parts.Pc.Remember(parts.Folder, server, signedIn);
        Start(server, new(ulong.Parse(signedIn.SteamId, CultureInfo.InvariantCulture)), signedIn.Token);
    }

    /// <summary>Comes from any thread, and often. The newest state is enough.</summary>
    void OnChanged(ClientState _)
    {
        if (Interlocked.Exchange(ref updating, 1) == 0) parts.Post(TakeState);
    }

    void TakeState()
    {
        Interlocked.Exchange(ref updating, 0);
        if (Client is null) return;
        (last, State) = (State, WithLastKnown(Client.State));
        if (Client.State.HasSnapshot) Remember(Client);
        foreach (var id in worlds.Keys.Except(State.Worlds.Keys).ToList()) worlds.Remove(id);
        foreach (var (id, status) in State.Worlds)
        {
            var isDone = false;
            if (worlds.TryGetValue(id, out var world)) isDone = world.Update(status);
            else worlds[id] = world = new(this, status);
            if (!isDone) continue;
            Ask(Questions.StopHosting(this, world));
            Tell?.Invoke(new(Texts["toastClosed", world.Name], Texts["toastClosedText"], id));
        }
        foreach (var toast in notifier.Compare(last, State, PlayerText, Settings, Texts)) Tell?.Invoke(toast);
        if (Page is WorldPageModel { World.Id: var shown } && !worlds.ContainsKey(shown)) Page = Overview;
        AskForUpdate();
        RefreshPages();
        _ = LoadPictures();
    }

    /// <returns>A file, or null to show the first letter of the name.</returns>
    public string? PictureOf(Player player) => pictures?.FileOf(player.Picture);

    async Task LoadPictures()
    {
        if (isLoadingPictures) return;
        isLoadingPictures = true;
        try
        {
            while (Client is { State.HasSnapshot: true } client && pictures is { } mine)
            {
                ImmutableHashSet<string> wanted = [.. client.State.Groups.SelectMany(g => g.Members).Select(m => m.Player.Picture).OfType<string>()];
                if (!mine.NeedsWork(wanted)) return;
                var done = await Quietly(async () => { await Task.Run(() => mine.Load(wanted, client.Api.GetPicture, default)); return mine; });
                foreach (var world in worlds.Values) world.Refresh();
                RefreshPages();
                // Without an answer the letters stay, and the next change tries again.
                if (done is null) return;
            }
        }
        finally { isLoadingPictures = false; }
    }

    /// <summary>Without a connection the player still sees which saves there are, but not who is hosting them now.</summary>
    ClientState WithLastKnown(ClientState state) => state.HasSnapshot || lastKnown is null ? state : state with
    {
        Groups = lastKnown.Groups,
        Worlds = state.Worlds.AddRange(lastKnown.Worlds.Where(w => !state.Worlds.ContainsKey(w.Id))
            .Select(w => KeyValuePair.Create(w.Id, new WorldStatus(w.Id, w.GroupId, null, Phase.Idle, false)))),
    };

    public World? LastKnownWorld(Guid id) => lastKnown?.Worlds.Find(w => w.Id == id);

    void Remember(CrewClient client)
    {
        // Who is hosting changes all the time and would be wrong later anyway.
        var now = new Snapshot(client.State.Groups, [.. client.State.Worlds.Values.Select(w => w.World).OfType<World>().Select(w => w with { Hosting = null }).OrderBy(w => w.Id)]);
        if (lastKnown is not null && lastKnown.Groups.SequenceEqual(now.Groups) && lastKnown.Worlds.SequenceEqual(now.Worlds)) return;
        lastKnown = now;
        parts.Folder.For(client.Api.Server, Player).LastKnown = now;
    }

    void RefreshPages()
    {
        Overview.Refresh();
        if (Page != Overview) Page.Refresh();
        LinkCrews();
        ShowAll();
    }

    void LinkCrews()
    {
        var here = (Page as CrewsModel)?.Crew?.Id;
        shownCrew = here ?? shownCrew;
        // The entries stay the same objects, so that the one under the keyboard focus stays too.
        ImmutableList<CrewLink> links = State.Groups.Count < 2 ? [] : [.. State.Groups.Select(g => CrewLinks.Find(l => l.Id == g.Id) ?? new(this, g.Id))];
        foreach (var link in links) link.Show(State.Groups.Find(g => g.Id == link.Id)!.Name, link.Id == here);
        if (!links.SequenceEqual(CrewLinks)) CrewLinks = links;
    }

    /// <summary>Time has passed, so "4 minutes ago" is no longer right.</summary>
    public void Tick()
    {
        foreach (var world in worlds.Values) world.Refresh();
        RefreshPages();
    }

    public void Go(PageModel page)
    {
        (Page, Notice) = (page, null);
        page.Refresh();
        LinkCrews();
        ShowAll();
    }

    public void OpenWorld(WorldModel world) => Go(new WorldPageModel(this, world));

    public void Open(Guid id)
    {
        if (worlds.TryGetValue(id, out var world)) OpenWorld(world);
        ShowWindow?.Invoke();
    }

    public void Show() => ShowWindow?.Invoke();

    public void Speak(string language)
    {
        Settings = Settings with { Language = language };
        Texts = Desktop.Texts.Current = Desktop.Texts.For(language);
        MakeButtons();
        foreach (var world in worlds.Values) world.Rebuild();
        Overview = new(this);
        Overview.Refresh();
        Page = Page switch
        {
            SettingsModel => new SettingsModel(this),
            WorldPageModel p => new WorldPageModel(this, p.World),
            SignInModel => new SignInModel(this),
            _ => Overview,
        };
        ShowAll();
        LanguageChanged?.Invoke();
    }

    /// <param name="theme">"light" or "dark", or null for the look of Windows.</param>
    public void Paint(string? theme)
    {
        Settings = Settings with { Theme = theme };
        ThemeChanged?.Invoke();
    }

    public void Ask(QuestionModel? question)
    {
        if (question is null || Question?.Key == question.Key || questions.Any(q => q.Key == question.Key)) return;
        if (Question is null) Question = question;
        else questions.Enqueue(question);
        ShowAll();
    }

    public void CloseQuestion()
    {
        Question = questions.TryDequeue(out var next) ? next : null;
        ShowAll();
    }

    /// <summary>A form is done. By now another question may be open.</summary>
    public void CloseForm(PageModel form)
    {
        if (Question?.Form == form) CloseQuestion();
    }

    public Task AskToDecide(WorldModel world) => Try(async () => Ask(await Questions.Open(this, world)));

    /// <summary>Passes a wish on to the client. An open question stays when the wish is not possible.</summary>
    public async Task Answer(WorldModel world, Wish wish)
    {
        if (Client is not { } client) return;
        var asked = Question;
        await Try(async () =>
        {
            if (await client.Ask(world.Id, wish) is { } no) Show(no);
            else if (asked is not null && Question == asked) CloseQuestion();
        });
    }

    /// <summary>Something has worked that cannot be seen on the page.</summary>
    public void Inform(string text)
    {
        Notice = text;
        ShowAll();
    }

    void Show(Sentence sentence)
    {
        Notice = Texts.Say(sentence);
        ShowAll();
    }

    /// <summary>Does something that can fail, and tells the player why.</summary>
    public async Task<bool> Try(Func<Task> work)
    {
        Notice = null;
        try
        {
            await work();
            ShowAll();
            return true;
        }
        catch (Exception e) when (Explain(e) is { } sentence)
        {
            Show(sentence);
            return false;
        }
    }

    /// <returns>Null when it worked, or the reason for a form to show.</returns>
    public async Task<string?> WhyNot(Func<Task> work)
    {
        try { await work(); return null; }
        catch (Exception e) when (Explain(e) is { } sentence) { return Texts.Say(sentence); }
    }

    /// <summary>For things nobody has clicked on. Without a connection there is simply no answer.</summary>
    public async Task<TAnswer?> Quietly<TAnswer>(Func<Task<TAnswer>> work) where TAnswer : class
    {
        try { return await work(); }
        catch (Exception e) when (Explain(e) is not null) { return null; }
    }

    internal static Sentence? Explain(Exception error) => error switch
    {
        RefusedException { Problem.Status: 401 } => new(Say.SignInAgain),
        RefusedException e => new(e.Problem.Title),
        ServerUnreachableException e => e.Sentence,
        UnexpectedFileException e => e.Sentence,
        // The client is stopping, or it did not answer in time.
        TimeoutException or OperationCanceledException or ObjectDisposedException or Akka.Actor.AskTimeoutException => new(Say.TryAgainSoon),
        IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception => new(Say.FileProblem, error.Message),
        _ => null,
    };

    /// <summary>Hosting, or something is on its way. Then the app must neither restart nor end without a warning.</summary>
    public bool IsWorking => IsSharing || (Client is { } client && (client.IsWorking
        || State.Worlds.Values.Any(w => w.IsMine || w.HasUnsentSave || w.Phase is not (Phase.Idle or Phase.NeedsDecision or Phase.Problem))));

    /// <param name="tell">The player has clicked on it and wants an answer in any case.</param>
    public async Task FindUpdate(bool tell = false)
    {
        if (isLookingForUpdate) return;
        isLookingForUpdate = true;
        try
        {
            readyUpdate = await parts.Updates.Find(default);
            if (tell) hasAskedForUpdate = false;
            AskForUpdate();
            if (tell) Notice = readyUpdate is null ? Texts["upToDate", Build.FullVersion ?? Build.Version] : IsWorking ? Texts["updateWaits", readyUpdate] : null;
        }
        catch (Exception) when (!tell)
        {
            // Without a connection the next search is tomorrow or at the next start.
        }
        catch (Exception)
        {
            Notice = Texts["updateFailed"];
        }
        finally
        {
            isLookingForUpdate = false;
            ShowAll();
        }
    }

    void AskForUpdate()
    {
        if (readyUpdate is not { } version || hasAskedForUpdate || IsWorking) return;
        hasAskedForUpdate = true;
        Ask(new(Texts["qUpdate", version], [Texts["qUpdateText"]],
        [
            new(Texts["nextStart"], CloseQuestion),
            new(Texts["restart"], async () =>
            {
                CloseQuestion();
                // Hosting may have begun while the question was open.
                if (IsWorking) { hasAskedForUpdate = false; Notice = Texts["updateWaits", version]; ShowAll(); return; }
                await End(install: true);
            }, Look.Main),
        ]));
    }

    public void AskToSignOut()
    {
        if (!IsWorking) { _ = SignOut(); return; }
        Ask(new(Texts["qSignOut"], [Texts["qSignOutText"]], [new(Texts["cancel"], CloseQuestion, Look.Main), new(Texts["signOut"], SignOut, Look.Danger)]));
    }

    public async Task SignOut()
    {
        if (Client is not { } client) return;
        // Without a connection the server keeps the device. It can be removed from another one.
        await Quietly(async () =>
        {
            if ((await client.Api.Devices()).Find(d => d.IsThisDevice) is { } device) await client.Api.RemoveDevice(device.Id);
            return this;
        });
        parts.Folder.ForgetAccount();
        await Stop();
        Go(new SignInModel(this));
    }

    /// <summary>Asks first when something would not be uploaded any more.</summary>
    public void Quit()
    {
        if (!IsWorking) { _ = End(install: false); return; }
        ShowWindow?.Invoke();
        Ask(new(Texts["qQuit"], [Texts["qQuitText"]], [new(Texts["quitNow"], () => End(install: false), Look.Danger), new(Texts["stay"], CloseQuestion, Look.Main)]));
    }

    async Task End(bool install)
    {
        await Stop();
        if (install) parts.Updates.InstallAfterExit();
        Ended?.Invoke();
    }
}

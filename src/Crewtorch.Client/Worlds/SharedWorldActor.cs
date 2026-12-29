using System.Collections.Immutable;
using Akka.Actor;
using Crewtorch.Client.Files;
using Crewtorch.Client.Server;
using Crewtorch.Core;
using Crewtorch.Games;
using Crewtorch.Protocol;

namespace Crewtorch.Client.Worlds;

/// <summary>What the player can ask for. The answer is null, or why it is not possible.</summary>
public abstract record Wish
{
    public sealed record Host : Wish;
    public sealed record TakeOver(Guid ExpectedSessionId) : Wish;
    public sealed record HandBack : Wish;
    public sealed record KeepHosting : Wish;
    public sealed record PushMine : Wish;
    public sealed record PullTheirs : Wish;
    public sealed record ItIsTheSharedWorld : Wish;
    public sealed record ItIsAnotherWorld : Wish;
    public sealed record PlaceInOlderGame : Wish;
    public sealed record UploadLibraryCopy : Wish;
    public sealed record ForgetLibraryCopy : Wish;

    /// <summary>Without access any more: leave the save on this PC and forget the shared world.</summary>
    public sealed record StopFollowing : Wish;
}

public sealed record WorldParts(
    Game Game, SteamId Player, ServerApi Api, Transfers Transfers, SaveFiles Files, IGameWatch Watch, TimeProvider Clock,
    Action<WorldStatus> Show, Action<HostStatus> Report, Func<bool> UploadOnlyAtEnd, TimeSpan LookEvery);

/// <summary>
/// Carries out the steps of the <see cref="Planner"/> for one world. Files and network are used outside the actor. What
/// they return is applied to the newest notes and written to disk before the next step begins.
/// </summary>
sealed class SharedWorldActor : ReceiveActor, IWithTimers
{
    public sealed record ServerSays(World? World, bool IsOnline, bool IsRemoved);
    public sealed record Ask(Wish Wish);
    public sealed record Answer(string? Problem);
    sealed record Tick;
    sealed record Looked(Sighting Sighting, string? Process, string CopyName);
    sealed record StepDone(Func<Notes, Notes> Change, World? Fresh = null, bool IsRemoved = false, string? Message = null, bool Pause = false);
    sealed record StepFailed(Exception Error);
    sealed record LookFailed(Exception Error);
    sealed record Progressed(double Part);
    sealed record HistoryLooked(Guid LibraryVersion, Guid Head, bool? IsLost);

    static readonly TimeSpan FirstPause = TimeSpan.FromSeconds(2), LongestPause = TimeSpan.FromMinutes(5), LongestLookPause = TimeSpan.FromMinutes(1), ReportEvery = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan KeepLibraryCopy = TimeSpan.FromDays(30);

    readonly WorldParts parts;
    readonly string folder;
    readonly JsonFile<Notes> file;
    readonly CancellationTokenSource stopping = new();
    Notes notes;
    World? world;
    bool isOnline, isRemoved, isOldCopyBack, stepRuns, lookRuns, lookIsOld, isSettled, askOlderGame, historyRuns;
    // A problem is forgotten as soon as something works again. A message stays until the player does something.
    string? process, problem, message, waitingFor;
    double? progress;
    LiveDetails live = LiveDetails.None;
    SaveFollower? follower;
    TimeSpan pause = FirstPause, lookPause = FirstPause;
    DateTimeOffset notBefore, lookNotBefore, historyNotBefore, lastReport;
    HostStatus? reported;
    (Guid LibraryVersion, Guid Head, bool IsLost)? history;
    WorldStatus? shown;

    public ITimerScheduler Timers { get; set; } = null!;

    public SharedWorldActor(Notes start, string folder, WorldParts parts)
    {
        (notes, this.folder, this.parts) = (start, folder, parts);
        file = NotesIn(folder);
        Receive<ServerSays>(OnServer);
        Receive<Ask>(m =>
        {
            var no = Wanted(m.Wish);
            Sender.Tell(new Answer(no));
            if (no is null) { (problem, message, notBefore, pause) = (null, null, default, FirstPause); Go(); }
        });
        Receive<Tick>(_ => OnTick());
        Receive<Looked>(OnLooked);
        Receive<StepDone>(OnDone);
        Receive<StepFailed>(m => { stepRuns = false; Failed(m.Error); });
        Receive<LookFailed>(m =>
        {
            lookRuns = lookIsOld = false;
            lookNotBefore = Now + lookPause;
            lookPause = lookPause * 2 < LongestLookPause ? lookPause * 2 : LongestLookPause;
            Failed(m.Error);
        });
        Receive<Progressed>(m => { progress = m.Part; Show(); });
        Receive<HistoryLooked>(m =>
        {
            historyRuns = false;
            if (m.IsLost is { } isLost) history = (m.LibraryVersion, m.Head, isLost);
            else historyNotBefore = Now + FirstPause;
            Go();
        });
    }

    public static JsonFile<Notes> NotesIn(string folder) => new(Path.Combine(folder, "state.json"), NotesJson.Default.Notes);

    string Outbox(string name) => Path.Combine(folder, "outbox", name);
    string IncomingFile => Path.Combine(folder, "incoming.save");
    string LibraryFile => Path.Combine(folder, "library.save");
    string InGame(string name) => Path.Combine(parts.Game.SaveFolder(parts.Player), name);
    DateTimeOffset Now => parts.Clock.GetUtcNow();

    /// <summary>
    /// Notes that cannot be written, for example on a full disk, must not stop this actor. Nothing has changed in memory
    /// then, so the same step comes again.
    /// </summary>
    protected override bool AroundReceive(Receive receive, object message)
    {
        try
        {
            return base.AroundReceive(receive, message);
        }
        catch (Exception e)
        {
            Failed(e);
            if (message is Ask) Sender.Tell(new Answer(problem));
            return true;
        }
    }

    protected override void PreStart()
    {
        process = parts.Watch.Running;
        // A save that appeared while neither the app nor that game was running belongs to a run of its own.
        if (notes.Run is { } run && run.Process != process) notes = notes with { Run = null };
        RemoveLeftovers();
        Follow();
        Timers.StartPeriodicTimer("tick", new Tick(), TimeSpan.Zero, parts.LookEvery);
    }

    protected override void PostStop()
    {
        stopping.Cancel();
        stopping.Dispose();
    }

    void RemoveLeftovers()
    {
        if (!Directory.Exists(Outbox(""))) return;
        foreach (var path in Directory.EnumerateFiles(Outbox("")))
            if (!notes.Queue.Any(q => q.File == Path.GetFileName(path))) SaveFiles.TryForget(path);
    }

    void Follow()
    {
        follower = notes.Placed is { } placed ? new(InGame(placed.FileName), parts.Game.Rules, parts.Clock) : null;
        isSettled = false;
    }

    /// <summary>First on the disk, then in memory.</summary>
    void Save(Notes next)
    {
        if (next == notes) return;
        file.Write(next);
        var placed = notes.Placed?.FileName;
        notes = next;
        if (next.Placed?.FileName != placed) Follow();
    }

    string? Wanted(Wish wish)
    {
        var closed = parts.Watch.Running is null;
        switch (wish)
        {
            case Wish.Host or Wish.TakeOver when !isOnline || world is null: return "The server cannot be reached right now.";
            case Wish.Host or Wish.TakeOver when !closed: return $"Close {parts.Game.Name} first.";
            case Wish.Host or Wish.TakeOver when Library == LibraryCheck.Lost: return "Decide first what happens with the save the server does not know.";
            case Wish.Host or Wish.TakeOver when notes.IsActive: return "This PC is still busy with this world.";
            case Wish.Host or Wish.TakeOver when !Directory.Exists(parts.Game.SaveFolder(parts.Player)):
                return $"No saves of {parts.Game.Name} were found for your Steam account. Start the game once and create a world.";
            case Wish.Host:
                Save(notes with { Pending = new Request.Take(Guid.NewGuid(), Guid.NewGuid(), Now), HandBack = false });
                return null;
            case Wish.TakeOver w:
                Save(notes with { Pending = new Request.Replace(Guid.NewGuid(), Guid.NewGuid(), Now, w.ExpectedSessionId), HandBack = false });
                return null;
            case Wish.HandBack when notes.SessionId is null: return "You are not hosting this world.";
            case Wish.HandBack:
                Save(notes with { HandBack = true });
                LookAgain();
                return null;
            case Wish.KeepHosting:
                if (notes.Pending is Request.Return) return "It is being handed back already.";
                Save(notes with { HandBack = false });
                return null;
            case Wish.PushMine or Wish.PullTheirs when notes.Choice is null: return "There is nothing to choose any more.";
            case Wish.PushMine or Wish.PullTheirs when !notes.Queue.IsEmpty || !isSettled && notes.Placed is not null:
                return "Your newest save is still being uploaded. Try again in a moment.";
            case Wish.PushMine or Wish.PullTheirs when !closed: return $"Close {parts.Game.Name} first.";
            case Wish.PushMine:
                if (world?.Hosting is { } hosting) return $"{NameOf(hosting.Host)} is hosting right now. Ask them to hand the world back first.";
                Save(notes with { Pending = new Request.Push(Guid.NewGuid(), notes.Choice!.VersionId, notes.Choice.SeenHeadId) });
                return null;
            case Wish.PullTheirs:
                Save(notes with
                {
                    Choice = null,
                    IsGivenUp = notes.Placed is not null,
                    Library = notes.Library is { } copy && copy.VersionId == notes.Choice!.VersionId ? copy with { IsGivenUp = true } : notes.Library,
                });
                return null;
            case Wish.ItIsTheSharedWorld when notes.Doubt is { IsIncomplete: true }: return "This save is not complete, so it cannot be shared.";
            case Wish.ItIsTheSharedWorld when notes.Doubt?.Stamp is null: return "There is no file to continue with.";
            case Wish.ItIsTheSharedWorld:
                Save(notes with { Accepted = notes.Doubt!.Stamp, Doubt = null });
                return null;
            case Wish.ItIsAnotherWorld when notes.Doubt is null: return "There is nothing to decide any more.";
            case Wish.ItIsAnotherWorld:
                // That file belongs to the player from now on. While hosting, the shared world is placed again in a free slot.
                Save(notes with { Doubt = null, Placed = null, Run = null, Accepted = null, Wanted = notes.SessionId is null ? null : notes.BasedOn });
                return null;
            case Wish.PlaceInOlderGame:
                askOlderGame = false;
                Save(notes with { PlaceInOlderGame = true });
                return null;
            case Wish.UploadLibraryCopy when !OffersLibrary || world is null: return "There is nothing to upload.";
            case Wish.UploadLibraryCopy:
                var library = notes.Library!;
                var name = Guid.NewGuid() + ".save";
                if (SaveFiles.CopyUnchanged(LibraryFile, Outbox(name)) != library.Hash) return "The copy on this PC is damaged.";
                Save(notes with { Queue = [new(library.VersionId, Guid.NewGuid(), name, library.Hash, library.Info, library.GameBuild, library.SavedAt)], BasedOn = world.Head.Id });
                return null;
            case Wish.ForgetLibraryCopy:
                Save(notes with { Library = null });
                SaveFiles.TryForget(LibraryFile);
                return null;
            case Wish.StopFollowing when !IsShutOut: return "You still have access to this world.";
            case Wish.StopFollowing when stepRuns: return "Try again in a moment.";
            case Wish.StopFollowing:
                // The newest save may exist only in the outbox, so it goes to the library, where it stays for a while.
                var newest = notes.Queue[^1];
                if (SaveFiles.Has(Outbox(newest.File), newest.Hash)) File.Copy(Outbox(newest.File), LibraryFile, overwrite: true);
                Save(new(notes.WorldId, notes.GroupId, notes.Game)
                {
                    Library = new(newest.VersionId, "", newest.Hash, newest.Info, newest.GameBuild, newest.SavedAt, Now, IsGivenUp: true),
                });
                RemoveLeftoversIfQuiet();
                return null;
            default: throw new ArgumentOutOfRangeException(nameof(wish));
        }
    }

    static string NameOf(Player player) => player.DisplayName ?? player.SteamId;

    void OnServer(ServerSays m)
    {
        if (m.IsOnline && !isOnline) (notBefore, pause, reported) = (default, FirstPause, null);
        (isOnline, isRemoved) = (m.IsOnline, m.IsRemoved);
        if (m.World is not null || m.IsRemoved) world = m.World;
        LookAtHistory();
        Go();
    }

    /// <summary>A save is waiting, but the player lost access to the world.</summary>
    bool IsShutOut => isRemoved && !notes.Queue.IsEmpty;

    /// <summary>
    /// After a restored backup the server can know less than this PC. Until that is known, the library copy may be the
    /// only one of its kind.
    /// </summary>
    LibraryCheck Library => notes.Library is not { IsGivenUp: false } library || world?.Head.Id == library.VersionId ? LibraryCheck.Known
        : world is null || history is not { } h || h.LibraryVersion != library.VersionId || h.Head != world.Head.Id ? LibraryCheck.Unknown
        : h.IsLost ? LibraryCheck.Lost : LibraryCheck.Known;

    bool IsBusyWithoutHostWish => notes.Pending is Request.Take or Request.Replace ? (notes with { Pending = null }).IsActive : notes.IsActive;
    bool OffersLibrary => Library == LibraryCheck.Lost && !notes.IsActive;

    void LookAtHistory()
    {
        if (historyRuns || !isOnline || IsBusyWithoutHostWish || Library != LibraryCheck.Unknown || world is not { } now || Now < historyNotBefore) return;
        historyRuns = true;
        var (self, stop, library) = (Self, stopping.Token, notes.Library!);
        _ = Task.Run(async () =>
        {
            bool? isLost = null;
            try { isLost = IsLost(await parts.Api.Versions(now.GroupId, now.Id, stop), library); }
            catch (Exception e) when (e is RefusedException or ServerUnreachableException or OperationCanceledException) { }
            self.Tell(new HistoryLooked(library.VersionId, now.Head.Id, isLost));
        });
    }

    /// <summary>The server removes old versions first. So one that is missing while an older one is still there was lost.</summary>
    static bool IsLost(ImmutableList<Protocol.Version> versions, LibraryCopy library) =>
        !versions.Exists(v => v.Id == library.VersionId)
        && versions.Exists(v => !v.Pinned && v.Kind != VersionKind.SideCopy && v.CreatedAt < library.SavedAt);

    /// <summary>What was seen so far no longer counts, not even the result of a look that is still going on.</summary>
    void LookAgain() => (isSettled, lookIsOld) = (false, lookRuns);

    void OnTick()
    {
        var before = process;
        process = parts.Watch.Running;
        if (process != before) LookAgain(); // The game may have saved right before it was closed.
        if (process is not null && notes.Placed is not null && notes.Run?.Process != process) Save(notes with { Run = new(Guid.NewGuid(), process) });
        if (notes.SessionId is not null) live = parts.Watch.Live;
        if (notes.Library is { } library && Now - library.KeptSince > KeepLibraryCopy && !notes.IsActive && Library == LibraryCheck.Known)
        {
            Save(notes with { Library = null });
            SaveFiles.TryForget(LibraryFile);
        }
        isOldCopyBack = notes is { Placed: null, Step: FileStep.None, Library: { } old } && IsBack(old);
        LookAtHistory();
        Look();
        Go();
    }

    /// <summary>Steam Cloud can bring back a save that was moved out. It is left alone, but the player should not load it.</summary>
    bool IsBack(LibraryCopy old)
    {
        var path = InGame(old.FileName);
        return Stamp.Of(path) is { } stamp && stamp.Size == Stamp.Of(LibraryFile)?.Size && parts.Game.Read(path) == old.Info;
    }

    void Look()
    {
        if (lookRuns || Now < lookNotBefore || follower is not { } eyes || notes.Placed is not { } placed || notes.Step != FileStep.None) return;
        lookRuns = true;
        var (self, accepted, name, now) = (Self, notes.Accepted, Guid.NewGuid() + ".save", process);
        var copy = Outbox(name);
        _ = Task.Run(() =>
        {
            Sighting sighting;
            try { sighting = eyes.Look(placed.Stamp, placed.Hash, placed.Info, accepted, () => copy); }
            catch (Exception e) { self.Tell(new LookFailed(e)); return; }
            self.Tell(new Looked(sighting, now, name));
        });
    }

    void OnLooked(Looked m)
    {
        lookRuns = false;
        var isOld = lookIsOld;
        (lookIsOld, lookPause) = (false, FirstPause);
        if (notes.Placed is not { } placed) return;
        isSettled = m.Sighting is Sighting.Known && !isOld;
        switch (m.Sighting)
        {
            case Sighting.Known:
                Save(notes with { Doubt = null });
                break;
            case Sighting.Finished { Copy: "" } same:
                Save(notes with { Placed = placed with { Stamp = same.Stamp }, Accepted = null, Doubt = null });
                break;
            case Sighting.Finished save:
                var run = notes.Run ?? new(Guid.NewGuid(), m.Process ?? "");
                // The player can be wrong, so what was uploaded before must stay in the history.
                if (save.Stamp == notes.Accepted) run = run with { Id = Guid.NewGuid() };
                var outgoing = new Outgoing(Guid.NewGuid(), run.Id, m.CopyName, save.Hash, save.Info, parts.Watch.InstalledBuild ?? "", save.Stamp.ModifiedAt);
                // A newer save of the same run replaces one that was not sent yet.
                var replaced = notes.Queue.LastOrDefault() is { RequestId: null } last && last.RunId == run.Id ? last : null;
                Save(notes with
                {
                    Placed = placed with { Hash = save.Hash, Stamp = save.Stamp, Info = save.Info },
                    Run = run,
                    Accepted = null,
                    Doubt = null,
                    Queue = (replaced is null ? notes.Queue : notes.Queue.Remove(replaced)).Add(outgoing),
                });
                if (replaced is not null) SaveFiles.Forget(Outbox(replaced.File));
                break;
            // Decided just now, while this look was still going on.
            case Sighting.Doubtful { IsIncomplete: false } old when old.Stamp is not null && old.Stamp == notes.Accepted: break;
            case Sighting.Doubtful doubt:
                Save(notes with { Doubt = new(doubt.Reason, doubt.Stamp, doubt.IsIncomplete) });
                break;
        }
        Go();
    }

    void Go()
    {
        if (!stepRuns && Now >= notBefore)
        {
            var next = Next();
            if (next is NextStep.Place or NextStep.MoveOut or NextStep.AskToHandBack)
            {
                // The game may have been started since the last look.
                process = parts.Watch.Running;
                next = Next();
            }
            waitingFor = (next as NextStep.Wait)?.For;
            askOlderGame = next is NextStep.AskAboutOlderGame;
            if (Do(next) is { } work) Start(work);
        }
        Show();
        Report();
    }

    NextStep Next() => Planner.Next(new(notes, world, isOnline && world is not null, isRemoved, process is not null, isSettled && !lookRuns,
        parts.UploadOnlyAtEnd(), parts.Watch.InstalledBuild, Now,
        notes is { Step: FileStep.Placing, SlotName: { } slot } && File.Exists(InGame(slot)), Library));

    void Start(Func<CancellationToken, Task<StepDone>> work)
    {
        stepRuns = true;
        var (self, stop) = (Self, stopping.Token);
        _ = Task.Run(async () =>
        {
            try { self.Tell(await work(stop)); }
            catch (Exception e) { self.Tell(new StepFailed(e)); }
        });
    }

    Func<CancellationToken, Task<StepDone>>? Do(NextStep next)
    {
        var (n, api) = (notes, parts.Api);
        switch (next)
        {
            case NextStep.GiveUpRequest m:
                Save(n with { Pending = null });
                message = m.Why;
                return null;

            case NextStep.SendRequest m:
                return stop => Send(m.Request, stop);

            case NextStep.Download m:
                return async stop =>
                {
                    var version = (await api.Versions(n.GroupId, n.WorldId, stop)).Find(v => v.Id == m.VersionId)
                        ?? throw new UnexpectedFileException("The server no longer has this version.");
                    if (version.Files is not [var entry] || !parts.Game.Rules.IsSaveFileName(entry.Path))
                        throw new UnexpectedFileException("The files of this world do not fit the game. Nothing was placed.");
                    await parts.Transfers.Download(api, n.GroupId, entry, IncomingFile, Tell, stop);
                    if (parts.Game.Read(IncomingFile) is not { } info || parts.Game.Rules.SharedFileName(info) != entry.Path)
                        throw new UnexpectedFileException("This is not a valid save of the game. Nothing was placed.");
                    return new(x => x with { Incoming = new(version.Id, entry.Sha256, info, version.GameBuild) });
                };

            case NextStep.Place:
                if (n.Step != FileStep.Placing)
                {
                    var used = Directory.EnumerateFileSystemEntries(parts.Game.SaveFolder(parts.Player)).Select(p => Path.GetFileName(p)).ToList();
                    Save(n = n with { Step = FileStep.Placing, SlotName = parts.Game.Rules.FreeSlot(n.Incoming!.Info, used) });
                }
                var gameRuns = process is not null;
                return _ =>
                {
                    var (incoming, target) = (n.Incoming!, InGame(n.SlotName!));
                    if (!File.Exists(target) && gameRuns) return Task.FromResult(new StepDone(x => x)); // The game is just replacing it.
                    if (File.Exists(target) && !SaveFiles.Has(target, incoming.Hash))
                    {
                        // The app was stopped after the file became visible, and the game has saved since then. The
                        // follower uploads it. Only another world means that somebody else took the name.
                        var info = parts.Game.Read(target);
                        if (info is null && gameRuns) throw new UnexpectedFileException("Waiting until the game has finished saving.");
                        if (info is null || (info.Kind == incoming.Info.Kind && info.Mark == incoming.Info.Mark))
                        {
                            SaveFiles.ForgetPlacing(target, incoming.Hash);
                            return Task.FromResult(new StepDone(x => IsPlaced(x, new(n.SlotName!, incoming.Hash, new(-1, default), incoming.Info))));
                        }
                    }
                    try
                    {
                        parts.Files.Place(IncomingFile, target, incoming.Hash);
                    }
                    catch (UnexpectedFileException) when (File.Exists(target) && !SaveFiles.Has(target, incoming.Hash))
                    {
                        // Somebody else used the name in the meantime. Choose another one.
                        return Task.FromResult(new StepDone(x => x with { Step = FileStep.None, SlotName = null }));
                    }
                    catch (Exception e) when (e is FileNotFoundException or UnexpectedFileException && !SaveFiles.Has(IncomingFile, incoming.Hash))
                    {
                        return Task.FromResult(new StepDone(x => x with { Step = FileStep.None, SlotName = null, Incoming = null }));
                    }
                    // The game may be running already, so the time is only trusted together with the content.
                    var stamp = Stamp.Of(target);
                    var placed = new Placed(n.SlotName!, incoming.Hash, stamp is not null && SaveFiles.Has(target, incoming.Hash) ? stamp : new(-1, default), incoming.Info);
                    return Task.FromResult(new StepDone(x => IsPlaced(x, placed)));
                };

                static Notes IsPlaced(Notes x, Placed placed) =>
                    x with { Step = FileStep.None, SlotName = null, Incoming = null, Wanted = null, Placed = placed, Run = null, IsGivenUp = false };

            case NextStep.UndoPlacing:
                if (n is { SlotName: { } slot, Incoming: { } unused }) SaveFiles.ForgetPlacing(InGame(slot), unused.Hash);
                return _ => Task.FromResult(new StepDone(x => x with { Step = FileStep.None, SlotName = null }));

            case NextStep.CheckHandBack m:
                return async stop =>
                {
                    var fresh = await Fetch(stop);
                    // Still hosting: the newer save goes first, and the world is handed back after it.
                    return fresh?.Hosting?.SessionId == m.SessionId
                        ? new(x => x with { Pending = null }, fresh)
                        : new(x => x with { Pending = null, SessionId = null, HandBack = false, Wanted = null, Incoming = null }, fresh, fresh is null);
                };

            case NextStep.CheckHead m:
                return async stop =>
                {
                    var fresh = await Fetch(stop);
                    if (fresh?.Hosting?.SessionId != m.SessionId || fresh.Head.Id == n.BasedOn) return new(x => x, fresh, fresh is null);
                    if (n.Placed is not { } placed) return new(x => x with { BasedOn = fresh.Head.Id, Wanted = fresh.Head.Id, Incoming = null }, fresh);
                    // The server lost my last save. It is sent once more, and then the player decides.
                    var name = Guid.NewGuid() + ".save";
                    if (SaveFiles.CopyUnchanged(InGame(placed.FileName), Outbox(name)) != placed.Hash) return new(x => x, fresh, Pause: true);
                    var again = new Outgoing(Guid.NewGuid(), Guid.NewGuid(), name, placed.Hash, placed.Info, parts.Watch.InstalledBuild ?? "", placed.Stamp.ModifiedAt);
                    return new(x => x.Queue.IsEmpty ? x with { Queue = [again] } : x, fresh);
                };

            case NextStep.PrepareCommit m:
                return async stop =>
                {
                    // A live message can be older than an answer. Making a side copy without need would be a nuisance, so look again.
                    var fresh = m.AsSideCopy ? await Fetch(stop) : world;
                    var isHost = n.SessionId is { } mine && fresh?.Hosting?.SessionId == mine && fresh.Head.Id == n.BasedOn;
                    return new(x => x with
                    {
                        Queue = x.Queue.IsEmpty || x.Queue[0].RequestId is not null
                            ? x.Queue
                            : x.Queue.SetItem(0, x.Queue[0] with { RequestId = Guid.NewGuid(), AsSideCopy = !isHost, BasedOn = x.BasedOn }),
                    }, fresh);
                };

            case NextStep.Upload m:
                return stop => Upload(m.Save, stop);

            case NextStep.AskToHandBack m:
                Save(n with { Pending = new Request.Return(Guid.NewGuid(), m.SessionId, m.LastVersionId) });
                return stop => Send(notes.Pending!, stop);

            case NextStep.AcceptTakeover:
                return async stop =>
                {
                    var fresh = await Fetch(stop);
                    if (fresh?.Hosting?.SessionId == n.SessionId) return new(x => x, fresh);
                    var who = fresh?.Hosting is { } hosting ? $"{NameOf(hosting.Host)} has taken over this world."
                        : fresh is null ? "You no longer have access to this world."
                        : "You are no longer hosting this world.";
                    return new(x => x with { SessionId = null, HandBack = false, Wanted = null, Incoming = null }, fresh, fresh is null, who);
                };

            case NextStep.MoveOut:
                Save(n = n with { Step = FileStep.MovingOut });
                return _ =>
                {
                    var (placed, source) = (n.Placed!, InGame(n.Placed!.FileName));
                    try
                    {
                        parts.Files.MoveOut(source, LibraryFile, placed.Hash);
                    }
                    catch (UnexpectedFileException) when (File.Exists(source))
                    {
                        // It changed at the last moment. Look at it like at any other new save.
                        return Task.FromResult(new StepDone(x => x with { Step = FileStep.None }));
                    }
                    catch (UnexpectedFileException)
                    {
                        return Task.FromResult(new StepDone(x => x with { Step = FileStep.None, Placed = null, Run = null },
                            Message: "The save was removed from the game folder. The group has everything that was uploaded."));
                    }
                    var copy = new LibraryCopy(n.BasedOn!.Value, placed.FileName, placed.Hash, placed.Info, parts.Watch.InstalledBuild ?? "", placed.Stamp.ModifiedAt, Now, n.IsGivenUp);
                    return Task.FromResult(new StepDone(x => x with { Step = FileStep.None, Placed = null, Run = null, Library = copy, IsGivenUp = false }));
                };

            default: return null;
        }
    }

    void Tell(double part) => self!.Tell(new Progressed(part));
    readonly IActorRef self = Context.Self;

    /// <returns>Null when the player has no access any more.</returns>
    async Task<World?> Fetch(CancellationToken stop)
    {
        try
        {
            return (await parts.Api.Worlds(notes.GroupId, stop)).Find(w => w.Id == notes.WorldId);
        }
        catch (RefusedException e) when (e.Is("NotFound"))
        {
            return null;
        }
    }

    async Task<StepDone> Send(Request request, CancellationToken stop)
    {
        var (group, id, api) = (notes.GroupId, notes.WorldId, parts.Api);
        try
        {
            Func<Notes, Notes> change;
            switch (request)
            {
                case Request.Take r:
                    change = Took(r.SessionId, await api.Host(group, id, new(r.RequestId, r.SessionId), stop));
                    break;
                case Request.Replace r:
                    change = Took(r.SessionId, await api.TakeOver(group, id, new(r.RequestId, r.ExpectedSessionId, r.SessionId), stop));
                    break;
                case Request.Return r:
                    await api.HandBack(group, id, new(r.RequestId, r.SessionId, r.LastVersionId), stop);
                    change = x => x with { Pending = null, SessionId = null, HandBack = false, Wanted = null, Incoming = null };
                    break;
                case Request.Push r:
                    await api.Push(group, id, r.VersionId, new(r.RequestId, r.ExpectedHeadId), stop);
                    change = x => x with { Pending = null, Choice = null };
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(request));
            }
            var fresh = await Fetch(stop);
            return new(change, fresh, fresh is null);
        }
        catch (RefusedException e) when (e.Problem.Status != 401)
        {
            var fresh = await Fetch(stop);
            return new(x => (e.Problem.Code, x.Choice) switch
            {
                (nameof(RefusalCode.HeadMoved), { } choice) when request is Request.Push =>
                    x with { Pending = null, Choice = choice with { SeenHeadId = e.Problem.HeadId ?? choice.SeenHeadId } },
                (nameof(RefusalCode.VersionNotFound) or nameof(RefusalCode.NotASideCopy), _) when request is Request.Push => x with { Pending = null, Choice = null },
                _ => x with { Pending = null, HandBack = false },
            }, fresh, fresh is null, e.Problem.Host is { } host ? $"{e.Problem.Title} ({NameOf(host)})" : e.Problem.Title);
        }
    }

    static Func<Notes, Notes> Took(Guid session, Done done) => x => x with
    {
        Pending = null,
        SessionId = done.SessionId ?? session,
        BasedOn = done.HeadId,
        Wanted = done.HeadId,
        Incoming = null,
        PlaceInOlderGame = false,
        IsGivenUp = false,
        HandBack = false,
    };

    async Task<StepDone> Upload(Outgoing save, CancellationToken stop)
    {
        var (n, api, path) = (notes, parts.Api, Outbox(save.File));
        if (!SaveFiles.Has(path, save.Hash) && !(n.Placed is { } placed && placed.Hash == save.Hash && SaveFiles.CopyUnchanged(InGame(placed.FileName), path) == save.Hash))
        {
            // The copy was deleted or damaged from outside. Later saves must not wait for it.
            if ((await api.Versions(n.GroupId, n.WorldId, stop)).Exists(v => v.Id == save.VersionId)) return await Stored(save, stop);
            return new(x => x with { Queue = x.Queue.RemoveAll(q => q.VersionId == save.VersionId) }, await Fetch(stop),
                Message: $"The copy of your save from {save.SavedAt.ToLocalTime():t} was deleted or damaged before it was uploaded. Newer saves are not affected.");
        }
        var entry = Transfers.Describe(path, parts.Game.Rules.SharedFileName(save.Info));
        var version = new VersionUpload(save.VersionId, save.RunId, save.GameBuild, [entry], save.BasedOn, save.Info.Progress);
        try
        {
            await parts.Transfers.Upload(api, n.GroupId, path, entry, Tell, stop);
            if (save.AsSideCopy) await api.CommitSideCopy(n.GroupId, n.WorldId, new(save.RequestId!.Value, version), stop);
            else await api.CommitRun(n.GroupId, n.WorldId, new(save.RequestId!.Value, n.SessionId!.Value, version), stop);
        }
        catch (RefusedException e) when (e.Is("DataMissing"))
        {
            throw new ServerUnreachableException(e.Message, e);
        }
        catch (RefusedException e) when (e.Problem.Code is nameof(RefusalCode.NotHosting) or nameof(RefusalCode.HeadMoved)
            or nameof(RefusalCode.VersionExists) or nameof(RefusalCode.RequestIdReused))
        {
            // Not stored. Decide again with what the server knows now.
            var newId = e.Problem.Code is nameof(RefusalCode.VersionExists) or nameof(RefusalCode.RequestIdReused);
            // If the server refuses although everything looks right, asking again at once would never end.
            var now = await Fetch(stop);
            var isSame = !save.AsSideCopy && now?.Hosting?.SessionId == n.SessionId && now?.Head.Id == save.BasedOn;
            return new(x => x with
            {
                Queue = x.Queue.Replace(save, save with { RequestId = null, AsSideCopy = false, BasedOn = null, VersionId = newId ? Guid.NewGuid() : save.VersionId }),
            }, now, now is null, Pause: isSame);
        }
        return await Stored(save, stop);
    }

    async Task<StepDone> Stored(Outgoing save, CancellationToken stop)
    {
        var fresh = await Fetch(stop);
        if (save.AsSideCopy && fresh?.Hosting is { } hosting && hosting.SessionId == notes.SessionId)
        {
            // The app forgets this session below. If the server kept it, nobody could host.
            await parts.Api.HandBack(notes.GroupId, notes.WorldId, new(Guid.NewGuid(), hosting.SessionId, fresh.Head.Id), stop);
            fresh = await Fetch(stop);
        }
        return new(x =>
        {
            var next = x with
            {
                Queue = x.Queue.RemoveAll(q => q.VersionId == save.VersionId),
                BasedOn = save.VersionId,
                // Another world was in the slot and the shared one is still to be placed again.
                Wanted = x.Wanted is null ? null : save.VersionId,
            };
            return save.AsSideCopy
                ? next with { SessionId = null, HandBack = false, Wanted = null, Incoming = null, Choice = new(save.VersionId, fresh?.Head.Id ?? x.Choice?.SeenHeadId ?? save.BasedOn!.Value) }
                : next;
        }, fresh, fresh is null, save.AsSideCopy ? "You were no longer hosting this world. Your progress is safe on the server as a side copy." : null);
    }

    void OnDone(StepDone m)
    {
        var repeated = pause;
        (stepRuns, progress, problem, pause, notBefore) = (false, null, null, FirstPause, default);
        if (m.Pause)
        {
            notBefore = Now + repeated;
            pause = repeated * 2 < LongestPause ? repeated * 2 : LongestPause;
        }
        if (m.Fresh is not null) world = m.Fresh;
        if (m.IsRemoved) (isRemoved, world) = (true, null);
        if (m.Message is not null) message = m.Message;
        Save(m.Change(notes));
        RemoveLeftoversIfQuiet();
        Go();
    }

    void RemoveLeftoversIfQuiet()
    {
        if (!lookRuns) RemoveLeftovers();
    }

    void Failed(Exception error)
    {
        progress = null;
        problem = error switch
        {
            OperationCanceledException => null,
            ServerUnreachableException e => e.Message,
            RefusedException { Problem.Status: 401 } => "Sign in again. Your save is kept on this PC until then.",
            RefusedException e => e.Message,
            UnexpectedFileException e => e.Message,
            _ when SaveFollower.IsDiskFull(error) => "The disk is full. Nothing was changed.",
            IOException or UnauthorizedAccessException => $"A file could not be used: {error.Message}",
            _ => $"Unexpected problem: {error.Message}",
        };
        notBefore = Now + pause;
        pause = pause * 2 < LongestPause ? pause * 2 : LongestPause;
        Show();
    }

    Phase CurrentPhase(bool isMine)
    {
        if (notes.Doubt is not null || askOlderGame || (notes.Choice is not null && notes.Pending is null && notes.Queue.IsEmpty) || OffersLibrary || IsShutOut)
            return Phase.NeedsDecision;
        if (Now < notBefore) return Phase.Problem;
        if (notes.Step == FileStep.MovingOut) return Phase.MovingOut;
        if (notes.Pending is Request.Take or Request.Replace) return Phase.Taking;
        if (notes.HandBack || notes.Pending is Request.Return) return Phase.HandingBack;
        if (isMine && notes.Placed is null) return notes.Incoming is null ? Phase.Downloading : Phase.Placing;
        if (process is not null && notes.Placed is not null) return Phase.Playing;
        if (!notes.Queue.IsEmpty || notes.Pending is not null) return Phase.Uploading;
        return isMine ? isSettled ? Phase.Ready : Phase.Uploading : Phase.Idle;
    }

    void Show()
    {
        var isMine = notes.SessionId is not null;
        var phase = CurrentPhase(isMine);
        var question = IsShutOut ? Question.StopFollowing
            : notes.Doubt is { IsIncomplete: true } ? Question.ContinueWithLastSave
            : notes.Doubt is not null ? Question.IsItTheSharedWorld
            : askOlderGame ? Question.PlaceInOlderGame
            : phase != Phase.NeedsDecision ? Question.None
            : notes.Choice is not null ? Question.PushOrPull
            : Question.OfferLibraryCopy;
        var hint = isMine && notes.Placed is { } placed ? parts.Game.Rules.HowToLoad(placed.FileName, placed.Info, placed.Stamp.ModifiedAt) : null;
        var status = new WorldStatus(notes.WorldId, notes.GroupId, world, phase, isMine, notes.Doubt?.Reason ?? problem ?? message ?? waitingFor ?? (isOldCopyBack ? $"An old copy of this world is back in the game folder ({notes.Library!.FileName}). It is not shared. You can delete it in the game." : null), hint, progress,
            question, notes.Choice?.VersionId, !notes.Queue.IsEmpty || (notes.Placed is not null && !isSettled), isMine ? live : null);
        if (status == shown) return;
        shown = status;
        parts.Show(status);
    }

    void Report()
    {
        if (notes.SessionId is not { } session || !isOnline) return;
        var activity = notes.Placed is null ? HostActivity.Preparing
            : process is not null ? HostActivity.Playing
            : !notes.Queue.IsEmpty || !isSettled || notes.Doubt is not null ? HostActivity.Uploading
            : HostActivity.Idle;
        var status = new HostStatus(notes.WorldId, session, activity, live.Players, live.LastSaveAt);
        if (status == reported && Now - lastReport < ReportEvery) return;
        (reported, lastReport) = (status, Now);
        parts.Report(status);
    }
}

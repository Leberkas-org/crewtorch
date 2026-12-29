using System.Text;

namespace Crewtorch.Core.Tests;

/// <summary>
/// Three players use one world at random. Their PCs behave like the real app: a request without an answer is kept and
/// repeated, and a local save is only overwritten when everything in it was accepted by the server.
/// </summary>
sealed class Simulation(int seed)
{
    /// <summary>One finished save. It contains everything from the saves before it.</summary>
    sealed record Save(int Number, Save? Before);

    sealed class Pc(SteamId player)
    {
        public readonly SteamId Player = player;
        public bool Online = true, GameOpen;
        public Save? Local, Sent;
        public VersionId BasedOn;
        public SessionId? Session;
        public RunId Run;
        public VersionId? Choice;
        public VersionId SeenHead;
        public WorldCommand? Pending;
        public bool Unsent => Local != Sent;
    }

    readonly Random random = new(seed);
    readonly Pc[] pcs = [new(Sample.Anna), new(Sample.Ben), new(Sample.Cleo)];
    readonly Dictionary<VersionId, Save> contents = [];
    readonly List<Save> finished = [];
    readonly HashSet<Save> removedOnPurpose = [];
    readonly StringBuilder trace = new();
    WorldState state = null!;
    DateTimeOffset now = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public string Trace => trace.ToString();
    public HashSet<string> Seen { get; } = [];

    public void Run(int steps)
    {
        var first = Finish(null);
        var version = Upload(first, default, new RunId(NewGuid()));
        state = WorldRules.Create(new WorldId(NewGuid()), version, Sample.Anna, now);
        for (var i = 0; i < steps; i++)
        {
            now += TimeSpan.FromMinutes(random.Next(1, 60));
            var pc = pcs[random.Next(pcs.Length)];
            Step(pc);
            Check();
            trace.Append(i).Append(' ').Append(state.Head.Value).Append(' ').Append(state.Session?.Host.Value)
                .Append(' ').Append(state.Versions.Count).Append(' ').AppendLine(string.Join(',', pcs.Select(p => p.Local?.Number)));
        }
    }

    void Step(Pc pc)
    {
        switch (random.Next(20))
        {
            case 0: pc.Online = false; break;
            case 1 or 2: pc.Online = true; break;
            case 3: pc.GameOpen = false; break; // Closed or crashed. Only finished saves are on the disk.
            case 4 or 5 or 6 when pc is { GameOpen: false, Session: not null, Local: not null, Choice: null, Pending: null }:
                pc.GameOpen = true;
                pc.Run = new RunId(NewGuid());
                break;
            case 7 or 8 or 9 when pc.GameOpen: pc.Local = Finish(pc.Local); break;
            case 10 or 11 or 12: Sync(pc); break;
            case 13 when pc is { Online: true, Pending: null, Unsent: false, GameOpen: false, Session: null, Choice: null }:
                if (state.Session is { } other && random.Next(3) > 0)
                    Send(pc, new TakeOver(NewRequest(), pc.Player, other.Id, new SessionId(NewGuid()), Activity(other), random.Next(5) == 0));
                else
                    Send(pc, new TakeHosting(NewRequest(), pc.Player, new SessionId(NewGuid())));
                break;
            case 14 when pc is { Online: true, Pending: null, Unsent: false, GameOpen: false, Session: { } session }:
                Send(pc, new HandBack(NewRequest(), pc.Player, session, pc.BasedOn));
                break;
            case 15 when pc is { Online: true, Pending: null, Unsent: false, GameOpen: false, Choice: { } choice }:
                if (random.Next(3) == 0) { pc.Choice = null; Seen.Add("Pull"); }
                else Send(pc, new PushSideCopy(NewRequest(), pc.Player, choice, pc.SeenHead));
                break;
            case 16:
                Direct(new Restore(NewRequest(), pc.Player, AnyVersion(), new VersionId(NewGuid())));
                break;
            case 17:
                Direct(random.Next(3) > 0
                    ? new SetPinned(NewRequest(), pc.Player, AnyVersion(), random.Next(3) == 0)
                    : new EndSession(NewRequest(), pc.Player, state.Session?.Id ?? new SessionId(NewGuid()), random.Next(3) == 0));
                break;
            case 18 when random.Next(4) == 0:
                Direct(new DeleteVersion(NewRequest(), pc.Player, AnyVersion(), random.Next(2) == 0));
                break;
            case 19:
                if (random.Next(10) == 0) now += TimeSpan.FromDays(random.Next(20));
                foreach (var id in RetentionRules.Expired(state, new RetentionSettings(Runs: 4), now))
                    Change(new VersionRemoved(id, VersionRemoval.Expired));
                break;
        }
    }

    void Sync(Pc pc)
    {
        if (!pc.Online) return;
        if (pc.Pending is { } pending) { Send(pc, pending); return; }
        if (pc.Session is { } session && state.Session?.Id != session && !pc.Unsent) { pc.Session = null; return; }
        switch (MismatchRules.Check(new LocalCopy(pc.BasedOn, pc.Unsent, pc.Session), state))
        {
            case CopyStatus.CanUpload:
                Send(pc, new CommitRun(NewRequest(), pc.Player, pc.Session!.Value, Upload(pc.Local!, pc.BasedOn, pc.Run)));
                break;
            case CopyStatus.Mismatch:
                Send(pc, new CommitSideCopy(NewRequest(), pc.Player, Upload(pc.Local!, pc.BasedOn, pc.Run)));
                break;
        }
    }

    void Send(Pc pc, WorldCommand command)
    {
        pc.Pending = command;
        if (random.Next(10) == 0) return; // The request is lost.
        var decision = Decide(command);
        if (random.Next(10) == 0) { Seen.Add("AnswerLost"); return; }
        pc.Pending = null;

        switch (command, decision)
        {
            case (TakeHosting or TakeOver, Accepted { Outcome: { Session: { } session, Head: var head } }):
                // A late answer can name a session that has already ended, or a version that is gone.
                if (state.Session?.Id != session || !contents.TryGetValue(head, out var save) || state.Find(head) is null) break;
                pc.Session = session;
                pc.Local = pc.Sent = save;
                pc.BasedOn = head;
                break;
            case (CommitRun c, Accepted):
                pc.Sent = contents[c.Version.Id];
                pc.BasedOn = c.Version.Id;
                break;
            case (CommitSideCopy c, Accepted):
                pc.Sent = contents[c.Version.Id];
                pc.BasedOn = c.Version.Id;
                pc.Choice = c.Version.Id;
                pc.SeenHead = state.Head;
                pc.Session = null;
                break;
            case (HandBack, _): pc.Session = null; break;
            case (PushSideCopy, Accepted): pc.Choice = null; break;
            case (PushSideCopy, Refusal { Code: RefusalCode.HeadMoved }): pc.SeenHead = state.Head; break;
            case (PushSideCopy, Refusal { Code: not RefusalCode.AlreadyHosted }): pc.Choice = null; break;
        }
    }

    void Direct(WorldCommand command) => Decide(command);

    Decision Decide(WorldCommand command)
    {
        var decision = WorldRules.Decide(state, command, now);
        Seen.Add(command.GetType().Name + (decision is Refusal refusal ? refusal.Code.ToString() : ""));
        if (decision is Accepted accepted)
        {
            if (command is Restore restore && accepted.Changes.Count > 0) contents[restore.NewId] = contents[restore.Version];
            foreach (var change in accepted.Changes) Change(change);
        }
        return decision;
    }

    void Change(WorldEvent change)
    {
        if (change is HostingStarted && state.Session is not null) throw new InvalidOperationException("A second session started.");
        // Only deleting and retention may remove progress from the history. Replacing within a run may not.
        var before = change is VersionRemoved { Reason: not VersionRemoval.ReplacedInRun } ? InHistory() : null;
        state = WorldRules.Apply(state, change);
        if (before is not null) removedOnPurpose.UnionWith(before.Except(InHistory()));
    }

    void Check()
    {
        if (state.Find(state.Head) is null) throw new InvalidOperationException("The head is gone.");
        var safe = InHistory();
        foreach (var pc in pcs) AddWithEarlier(safe, pc.Local);
        foreach (var save in finished)
            if (!safe.Contains(save) && !removedOnPurpose.Contains(save))
                throw new InvalidOperationException($"Save {save.Number} is lost.");
    }

    HashSet<Save> InHistory()
    {
        var saves = new HashSet<Save>();
        foreach (var version in state.Versions) AddWithEarlier(saves, contents[version.Id]);
        return saves;
    }

    static void AddWithEarlier(HashSet<Save> saves, Save? save)
    {
        while (save is not null && saves.Add(save)) save = save.Before;
    }

    HostActivity Activity(HostingSession session)
    {
        var host = pcs.Single(p => p.Player == session.Host);
        return !host.Online ? HostActivity.Offline
            : random.Next(20) == 0 ? HostActivity.Unknown
            : host.GameOpen ? HostActivity.Playing
            : host.Unsent || host.Pending is not null ? HostActivity.Uploading
            : HostActivity.Idle;
    }

    Save Finish(Save? before)
    {
        var save = new Save(finished.Count, before);
        finished.Add(save);
        return save;
    }

    NewVersion Upload(Save save, VersionId basedOn, RunId run)
    {
        var id = new VersionId(NewGuid());
        contents[id] = save;
        return new(id, basedOn, run, "build", []);
    }

    VersionId AnyVersion() => state.Versions[random.Next(state.Versions.Count)].Id;
    RequestId NewRequest() => new(NewGuid());

    Guid NewGuid()
    {
        var bytes = new byte[16];
        random.NextBytes(bytes);
        return new Guid(bytes);
    }
}

public class SimulationTests
{
    const int Steps = 200;

    [Fact]
    public void Same_seed_gives_the_same_run()
    {
        static string Trace(int seed) { var s = new Simulation(seed); s.Run(Steps); return s.Trace; }
        Assert.Equal(Trace(42), Trace(42));
        Assert.NotEqual(Trace(42), Trace(43));
    }

    [Fact]
    public void No_finished_save_is_ever_lost()
    {
        var failures = new System.Collections.Concurrent.ConcurrentBag<(int Seed, string Message)>();
        var seen = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
        Parallel.For(0, 10_000, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, seed =>
        {
            var simulation = new Simulation(seed);
            try { simulation.Run(Steps); }
            catch (InvalidOperationException e) { failures.Add((seed, e.Message)); }
            foreach (var what in simulation.Seen) seen.AddOrUpdate(what, 1, (_, n) => n + 1);
        });
        Assert.True(failures.IsEmpty, $"{failures.Count} seeds failed, first: {failures.OrderBy(f => f.Seed).FirstOrDefault()}");

        // The run proves nothing about situations that never came up.
        string[] expected =
        [
            "AnswerLost", "Pull", "TakeOver", "TakeOverHostBusy", "TakeOverHostUnknown", "TakeHostingAlreadyHosted", "CommitRun",
            "CommitRunNotHosting", "CommitSideCopy", "HandBack", "PushSideCopy", "PushSideCopyAlreadyHosted", "PushSideCopyHeadMoved",
            "Restore", "SetPinned", "DeleteVersion", "EndSession",
        ];
        Assert.Equal(expected, expected.Where(seen.ContainsKey));
    }
}

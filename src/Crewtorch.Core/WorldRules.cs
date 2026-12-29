using System.Collections.Immutable;

namespace Crewtorch.Core;

public static class WorldRules
{
    public const int RememberedRequests = 50;

    public static WorldState Create(WorldId id, NewVersion first, SteamId by, DateTimeOffset now) =>
        new(id, first.Id, null, [ToVersion(first, null, by, VersionKind.Run, now)], []);

    public static Decision Decide(WorldState state, WorldCommand command, DateTimeOffset now)
    {
        if (state.Handled.Find(r => r.Id == command.RequestId) is { } handled)
            return handled.By == command.By && handled.What == command.What ? new Accepted(handled.Outcome, []) : new Refusal(RefusalCode.RequestIdReused);

        return command switch
        {
            TakeHosting c => Take(state, c, now),
            TakeOver c => Replace(state, c, now),
            EndSession c => End(state, c),
            HandBack c => Back(state, c),
            CommitRun c => Commit(state, c, now),
            CommitSideCopy c => KeepSideCopy(state, c, now),
            PushSideCopy c => Push(state, c, now),
            Restore c => RestoreOld(state, c, now),
            SetPinned c => Pin(state, c),
            DeleteVersion c => Delete(state, c),
            _ => throw new ArgumentOutOfRangeException(nameof(command), command, "Unknown command."),
        };
    }

    public static WorldState Apply(WorldState state, WorldEvent change) => change switch
    {
        HostingStarted e => state with { Session = e.Session },
        HostingEnded => state with { Session = null },
        VersionAdded e => state with { Versions = state.Versions.Add(e.Version) },
        VersionRemoved e => state with { Versions = state.Versions.RemoveAll(v => v.Id == e.Version) },
        VersionKindChanged e => Edit(state, e.Version, v => v with { Kind = e.Kind, KindSince = e.At }),
        VersionPinChanged e => Edit(state, e.Version, v => v with { Pinned = e.Pinned }),
        HeadMoved e => state with { Head = e.Head },
        RequestHandled e => state with { Handled = Remember(state, e.Request) },
        _ => throw new ArgumentOutOfRangeException(nameof(change), change, "Unknown event."),
    };

    static Decision Take(WorldState state, TakeHosting c, DateTimeOffset now) =>
        state.Session is { } session
            ? Hosted(session)
            : Accept(state, c, new HostingStarted(new(c.NewSession, c.By, now)));

    static Decision Replace(WorldState state, TakeOver c, DateTimeOffset now)
    {
        if (state.Session is not { } session || session.Id != c.Expected)
            return new Refusal(RefusalCode.SessionChanged, state.Session?.Host);
        if (!c.IsAdmin && c.Activity is not (HostActivity.Offline or HostActivity.Idle))
            return new Refusal(
                c.Activity == HostActivity.Unknown ? RefusalCode.HostUnknown : RefusalCode.HostBusy,
                session.Host, c.Activity);
        return Accept(state, c,
            new HostingEnded(session, SessionEnd.TakenOver, c.By),
            new HostingStarted(new(c.NewSession, c.By, now)));
    }

    static Decision End(WorldState state, EndSession c)
    {
        if (!c.IsAdmin) return new Refusal(RefusalCode.NotAdmin);
        return state.Session is { } session && session.Id == c.Session
            ? Accept(state, c, new HostingEnded(session, SessionEnd.EndedByAdmin, c.By))
            : new Refusal(RefusalCode.SessionChanged, state.Session?.Host);
    }

    static Decision Back(WorldState state, HandBack c)
    {
        if (!Holds(state, c.By, c.Session)) return NotHosting(state);
        return c.LastVersion == state.Head
            ? Accept(state, c, new HostingEnded(state.Session!, SessionEnd.HandedBack, c.By))
            : new Refusal(RefusalCode.LastVersionMissing, Head: state.Head);
    }

    static Decision Commit(WorldState state, CommitRun c, DateTimeOffset now)
    {
        if (!Holds(state, c.By, c.Session)) return NotHosting(state);
        if (c.Version.BasedOn != state.Head) return new Refusal(RefusalCode.HeadMoved, Head: state.Head);
        if (state.Find(c.Version.Id) is not null) return new Refusal(RefusalCode.VersionExists);

        var head = state.Find(state.Head)!;
        var replaces = head.Kind == VersionKind.Run && IsEarlierSave(head, c.Version, c.By);
        var added = ToVersion(c.Version, replaces ? head.ParentId : head.Id, c.By, VersionKind.Run, now);
        return replaces
            ? Accept(state, c, new VersionAdded(added), new HeadMoved(added.Id), new VersionRemoved(head.Id, VersionRemoval.ReplacedInRun))
            : Accept(state, c, new VersionAdded(added), new HeadMoved(added.Id));
    }

    static Decision KeepSideCopy(WorldState state, CommitSideCopy c, DateTimeOffset now)
    {
        if (state.Find(c.Version.Id) is not null) return new Refusal(RefusalCode.VersionExists);

        // Somebody who keeps playing after losing the session sends one side copy per autosave.
        var earlier = state.Versions.Find(v =>
            v.UploadedAsSideCopy && v.Id == c.Version.BasedOn && IsEarlierSave(v, c.Version, c.By));
        var added = ToVersion(c.Version, earlier is null ? c.Version.BasedOn : earlier.ParentId, c.By, VersionKind.SideCopy, now);
        return earlier is null
            ? Accept(state, c, new VersionAdded(added))
            : Accept(state, c, new VersionAdded(added), new VersionRemoved(earlier.Id, VersionRemoval.ReplacedInRun));
    }

    static Decision Push(WorldState state, PushSideCopy c, DateTimeOffset now)
    {
        if (state.Session is { } session) return Hosted(session);
        if (state.Find(c.Version) is not { } version) return new Refusal(RefusalCode.VersionNotFound);
        if (version.Kind != VersionKind.SideCopy) return new Refusal(RefusalCode.NotASideCopy);
        if (c.ExpectedHead != state.Head) return new Refusal(RefusalCode.HeadMoved, Head: state.Head);
        return Accept(state, c,
            new VersionKindChanged(state.Head, VersionKind.SideCopy, now),
            new VersionKindChanged(version.Id, VersionKind.Run, now),
            new HeadMoved(version.Id));
    }

    static Decision RestoreOld(WorldState state, Restore c, DateTimeOffset now)
    {
        if (state.Session is { } session) return Hosted(session);
        if (state.Find(c.Version) is not { } old) return new Refusal(RefusalCode.VersionNotFound);
        if (old.Id == state.Head) return new Refusal(RefusalCode.IsHead);
        if (c.ExpectedHead != state.Head) return new Refusal(RefusalCode.HeadMoved, Head: state.Head);
        if (state.Find(c.NewId) is not null) return new Refusal(RefusalCode.VersionExists);
        var copy = old with
        {
            Id = c.NewId,
            ParentId = state.Head,
            Author = c.By,
            CreatedAt = now,
            Kind = VersionKind.Restored,
            KindSince = now,
            Pinned = false,
        };
        return Accept(state, c, new VersionAdded(copy), new HeadMoved(copy.Id));
    }

    static Decision Pin(WorldState state, SetPinned c)
    {
        if (state.Find(c.Version) is not { } version) return new Refusal(RefusalCode.VersionNotFound);
        return version.Pinned == c.Pinned ? Accept(state, c) : Accept(state, c, new VersionPinChanged(version.Id, c.Pinned));
    }

    static Decision Delete(WorldState state, DeleteVersion c)
    {
        if (!c.IsAdmin) return new Refusal(RefusalCode.NotAdmin);
        if (c.Version == state.Head) return new Refusal(RefusalCode.IsHead);
        return state.Find(c.Version) is null
            ? new Refusal(RefusalCode.VersionNotFound)
            : Accept(state, c, new VersionRemoved(c.Version, VersionRemoval.Deleted));
    }

    static Accepted Accept(WorldState state, WorldCommand command, params WorldEvent[] changes)
    {
        var after = changes.Aggregate(state, Apply);
        var outcome = new Outcome(after.Head, after.Session?.Id);
        return new(outcome, [.. changes, new RequestHandled(new(command.RequestId, command.By, command.What, outcome))]);
    }

    static bool Holds(WorldState state, SteamId who, SessionId session) =>
        state.Session is { } current && current.Id == session && current.Host == who;

    static bool IsEarlierSave(SaveVersion earlier, NewVersion version, SteamId by) =>
        earlier.RunId == version.RunId && earlier.Author == by && !earlier.Pinned;

    static Refusal Hosted(HostingSession session) => new(RefusalCode.AlreadyHosted, session.Host);

    static Refusal NotHosting(WorldState state) => new(RefusalCode.NotHosting, state.Session?.Host, Head: state.Head);

    static SaveVersion ToVersion(NewVersion v, VersionId? parent, SteamId by, VersionKind kind, DateTimeOffset now) =>
        new(v.Id, parent, v.RunId, by, now, v.GameBuild, v.Files, kind, now, Progress: v.Progress);

    static WorldState Edit(WorldState state, VersionId id, Func<SaveVersion, SaveVersion> edit) =>
        state with { Versions = [.. state.Versions.Select(v => v.Id == id ? edit(v) : v)] };

    /// <summary>Keeps the last requests and all of the current session, so a long session can still repeat its first one.</summary>
    static ImmutableList<HandledRequest> Remember(WorldState state, HandledRequest request)
    {
        var all = state.Handled.Add(request);
        var old = all.Count - RememberedRequests;
        return old <= 0
            ? all
            : [.. all.Where((r, i) => i >= old || (r.Outcome.Session is { } s && s == state.Session?.Id))];
    }
}

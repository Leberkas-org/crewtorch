using System.Collections.Immutable;

namespace Crewtorch.Core;

public enum SessionEnd { HandedBack, TakenOver, EndedByAdmin }

public enum VersionRemoval { ReplacedInRun, Deleted, Expired }

public abstract record WorldEvent;
public sealed record HostingStarted(HostingSession Session) : WorldEvent;
public sealed record HostingEnded(HostingSession Session, SessionEnd Reason, SteamId By) : WorldEvent;
public sealed record VersionAdded(SaveVersion Version) : WorldEvent;
public sealed record VersionRemoved(VersionId Version, VersionRemoval Reason) : WorldEvent;
public sealed record VersionKindChanged(VersionId Version, VersionKind Kind, DateTimeOffset At) : WorldEvent;
public sealed record VersionPinChanged(VersionId Version, bool Pinned) : WorldEvent;
public sealed record HeadMoved(VersionId Head) : WorldEvent;
public sealed record RequestHandled(HandledRequest Request) : WorldEvent;

public enum RefusalCode
{
    AlreadyHosted,
    HostBusy,
    HostUnknown,
    NotHosting,
    SessionChanged,
    HeadMoved,
    LastVersionMissing,
    NotAdmin,
    VersionNotFound,
    NotASideCopy,
    IsHead,
    RequestIdReused,
    VersionExists,
}

/// <summary>The answer of the rules: either refused, or accepted with the changes to store.</summary>
public abstract record Decision;

/// <param name="Changes">Empty when the request was already handled earlier.</param>
public sealed record Accepted(Outcome Outcome, ImmutableList<WorldEvent> Changes) : Decision;

public sealed record Refusal(
    RefusalCode Code, SteamId? Host = null, HostActivity? Activity = null, VersionId? Head = null) : Decision;

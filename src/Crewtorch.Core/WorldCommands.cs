using System.Collections.Immutable;

namespace Crewtorch.Core;

public enum HostActivity
{
    Offline,
    Preparing,
    Playing,
    Uploading,

    /// <summary>Online, game closed, nothing left to download or upload.</summary>
    Idle,

    /// <summary>The server has just started and has not heard from the host yet.</summary>
    Unknown,
}

public sealed record NewVersion(
    VersionId Id, VersionId BasedOn, RunId RunId, string GameBuild, ImmutableList<SaveFile> Files,
    long? Progress = null);

public abstract record WorldCommand(RequestId RequestId, SteamId By)
{
    internal abstract string What { get; }
}

public sealed record TakeHosting(RequestId RequestId, SteamId By, SessionId NewSession) : WorldCommand(RequestId, By)
{
    internal override string What => $"TakeHosting {NewSession.Value}";
}

/// <param name="Expected">The session the member saw when confirming, so nobody else is replaced by accident.</param>
public sealed record TakeOver(
    RequestId RequestId, SteamId By, SessionId Expected, SessionId NewSession, HostActivity Activity, bool IsAdmin)
    : WorldCommand(RequestId, By)
{
    internal override string What => $"TakeOver {Expected.Value} {NewSession.Value}";
}

public sealed record EndSession(RequestId RequestId, SteamId By, SessionId Session, bool IsAdmin)
    : WorldCommand(RequestId, By)
{
    internal override string What => $"EndSession {Session.Value}";
}

/// <param name="LastVersion">The last version the host knows to be stored, or the head it started from.</param>
public sealed record HandBack(RequestId RequestId, SteamId By, SessionId Session, VersionId LastVersion)
    : WorldCommand(RequestId, By)
{
    internal override string What => $"HandBack {Session.Value} {LastVersion.Value}";
}

public sealed record CommitRun(RequestId RequestId, SteamId By, SessionId Session, NewVersion Version)
    : WorldCommand(RequestId, By)
{
    internal override string What => $"CommitRun {Version.Id.Value}";
}

public sealed record CommitSideCopy(RequestId RequestId, SteamId By, NewVersion Version) : WorldCommand(RequestId, By)
{
    internal override string What => $"CommitSideCopy {Version.Id.Value}";
}

/// <param name="ExpectedHead">The head the player saw when choosing.</param>
public sealed record PushSideCopy(RequestId RequestId, SteamId By, VersionId Version, VersionId ExpectedHead)
    : WorldCommand(RequestId, By)
{
    internal override string What => $"PushSideCopy {Version.Value}";
}

/// <param name="ExpectedHead">The head the player saw when choosing.</param>
public sealed record Restore(RequestId RequestId, SteamId By, VersionId Version, VersionId ExpectedHead, VersionId NewId)
    : WorldCommand(RequestId, By)
{
    internal override string What => $"Restore {Version.Value} {NewId.Value}";
}

public sealed record SetPinned(RequestId RequestId, SteamId By, VersionId Version, bool Pinned)
    : WorldCommand(RequestId, By)
{
    internal override string What => $"SetPinned {Version.Value} {Pinned}";
}

public sealed record DeleteVersion(RequestId RequestId, SteamId By, VersionId Version, bool IsAdmin)
    : WorldCommand(RequestId, By)
{
    internal override string What => $"DeleteVersion {Version.Value}";
}

using System.Collections.Immutable;

namespace Crewtorch.Core;

public enum VersionKind
{
    /// <summary>Progress from playing, on the line of the shared world.</summary>
    Run,

    /// <summary>A copy of an earlier version that somebody made the head.</summary>
    Restored,

    /// <summary>Kept so nothing is lost, but not part of the shared world's line.</summary>
    SideCopy,
}

public sealed record SaveFile(string Path, long Size, string Sha256, ImmutableList<string> Chunks);

/// <param name="KindSince">When the version got its current kind. Retention counts from here, so a head that
/// becomes a side copy after months does not expire at once.</param>
public sealed record SaveVersion(
    VersionId Id,
    VersionId? ParentId,
    RunId RunId,
    SteamId Author,
    DateTimeOffset CreatedAt,
    string GameBuild,
    ImmutableList<SaveFile> Files,
    VersionKind Kind,
    DateTimeOffset KindSince,
    bool Pinned = false);

public sealed record HostingSession(SessionId Id, SteamId Host, DateTimeOffset StartedAt);

/// <summary>What an accepted request is answered with.</summary>
public sealed record Outcome(VersionId Head, SessionId? Session);

public sealed record HandledRequest(RequestId Id, SteamId By, Outcome Outcome);

public sealed record WorldState(
    WorldId Id,
    VersionId Head,
    HostingSession? Session,
    ImmutableList<SaveVersion> Versions,
    ImmutableList<HandledRequest> Handled)
{
    public SaveVersion? Find(VersionId id) => Versions.Find(v => v.Id == id);
}

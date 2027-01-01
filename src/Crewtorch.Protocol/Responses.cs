using System.Collections.Immutable;
using Crewtorch.Core;

namespace Crewtorch.Protocol;

public sealed record ServerInfo(string Version, string MinimumAppVersion);

/// <param name="DisplayName">Null when the player still has to choose one.</param>
public sealed record SignedIn(string Token, string SteamId, string? DisplayName = null);
public sealed record Me(string SteamId, bool IsServerAdmin, string? DisplayName = null, bool CanCreateGroups = false);
public sealed record Device(Guid Id, string Name, DateTimeOffset CreatedAt, DateTimeOffset LastUsedAt, bool IsThisDevice);

/// <param name="Picture">The SHA-256 of the picture, or null without one.</param>
public sealed record Player(string SteamId, string? DisplayName = null, string? Picture = null);
public sealed record Member(Player Player, bool IsAdmin);
public sealed record Group(Guid Id, string Name, ImmutableList<Member> Members, long UsedBytes, long LimitBytes);
public sealed record Invite(string Url, DateTimeOffset ExpiresAt);

public sealed record MissingChunks(ImmutableList<string> Hashes);

public sealed record Version(
    Guid Id, Player Author, DateTimeOffset CreatedAt, string GameBuild,
    ImmutableList<FileEntry> Files, VersionKind Kind, bool Pinned,
    Guid? ParentId = null, long? Progress = null);

/// <param name="Players">Null when the game does not tell.</param>
/// <param name="LastContactAt">Set while the host is offline or unknown.</param>
public sealed record Hosting(
    Guid SessionId, Player Host, DateTimeOffset StartedAt, HostActivity Activity,
    int? Players = null, DateTimeOffset? LastSaveAt = null, DateTimeOffset? LastContactAt = null);

/// <param name="LastPlayedBy">Not the author of the head when an old version was restored.</param>
public sealed record World(
    Guid Id, Guid GroupId, string Name, string Game, Version Head, Player LastPlayedBy, DateTimeOffset LastPlayedAt,
    Hosting? Hosting = null);

public sealed record Done(Guid HeadId, Guid? SessionId = null);

/// <summary>A refused request, sent as problem details. <c>Code</c> is a <see cref="RefusalCode"/> or a code of the server.</summary>
public sealed record Problem(
    string Title, int Status, string Code, Player? Host = null, HostActivity? Activity = null,
    Guid? HeadId = null, ImmutableList<string>? Missing = null);

using System.Collections.Immutable;

namespace Crewtorch.Protocol;

// IDs are plain Guids and Steam IDs are strings on the wire. The receiver turns them into the types of Crewtorch.Core.

public sealed record ExchangeCode(string Code, string Secret, string DeviceName);
public sealed record SetDisplayName(string DisplayName);

public sealed record CreateGroup(string Name);
public sealed record AddMember(string SteamId);
public sealed record SetRole(bool IsAdmin);
public sealed record UseInvite(string Code);

public sealed record FindMissingChunks(ImmutableList<string> Hashes);

public sealed record FileEntry(string Path, long Size, string Sha256, ImmutableList<string> Chunks);
public sealed record VersionUpload(Guid Id, Guid RunId, string GameBuild, ImmutableList<FileEntry> Files, Guid? BasedOn = null, long? Progress = null);

public sealed record AddWorld(Guid RequestId, Guid WorldId, string Name, string Game, VersionUpload Version);
public sealed record RenameWorld(string Name);

public sealed record TakeHostingRequest(Guid RequestId, Guid NewSessionId);
public sealed record TakeOverRequest(Guid RequestId, Guid ExpectedSessionId, Guid NewSessionId);
public sealed record EndSessionRequest(Guid RequestId, Guid SessionId);
public sealed record HandBackRequest(Guid RequestId, Guid SessionId, Guid LastVersionId);
public sealed record CommitRunRequest(Guid RequestId, Guid SessionId, VersionUpload Version);
public sealed record CommitSideCopyRequest(Guid RequestId, VersionUpload Version);
public sealed record PushSideCopyRequest(Guid RequestId, Guid ExpectedHeadId);
public sealed record RestoreRequest(Guid RequestId, Guid ExpectedHeadId, Guid NewVersionId);
public sealed record SetPinnedRequest(Guid RequestId, bool Pinned);
public sealed record DeleteVersionRequest(Guid RequestId);

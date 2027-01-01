using Crewtorch.Core;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Crewtorch.Server.Data;

sealed class UserDoc
{
    [BsonId] public required string SteamId { get; init; }
    public string? DisplayName { get; set; }
}

/// <summary>The picture of a player on Steam, as far as there is one.</summary>
sealed class PictureDoc
{
    [BsonId] public required string SteamId { get; init; }
    public string? Hash { get; init; }
    public byte[]? Data { get; init; }
    public DateTime LookedAt { get; init; }
}

sealed class DeviceDoc
{
    public Guid Id { get; init; }
    public required string SteamId { get; init; }
    public required string TokenHash { get; init; }
    public required string Name { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime LastUsedAt { get; init; }
}

/// <summary>A sign-in on its way: first waiting for Steam (by state), then for the app (by code).</summary>
sealed class LoginDoc
{
    /// <summary>The hash of the state or code.</summary>
    public required string Id { get; init; }
    public required string Challenge { get; init; }
    public int Port { get; init; }
    public string? SteamId { get; init; }
    public DateTime ExpiresAt { get; init; }
}

sealed class MemberDoc
{
    public required string SteamId { get; init; }
    public bool IsAdmin { get; init; }
}

sealed class GroupDoc
{
    public Guid Id { get; init; }
    public required string Name { get; init; }
    public List<MemberDoc> Members { get; init; } = [];

    public MemberDoc? Find(SteamId player) => Members.Find(m => m.SteamId == player.Text());
}

sealed class InviteDoc
{
    /// <summary>The hash of the code in the link.</summary>
    public required string Id { get; init; }
    public Guid GroupId { get; init; }
    public DateTime ExpiresAt { get; init; }
}

sealed class SessionDoc
{
    public Guid Id { get; init; }
    public required string Host { get; init; }
    public DateTime StartedAt { get; init; }
}

/// <summary>Everything about a version that can change, and what lists need. The files are in <see cref="VersionDoc"/>.</summary>
sealed class VersionEntry
{
    public Guid Id { get; init; }
    public Guid? ParentId { get; init; }
    public Guid RunId { get; init; }
    public required string Author { get; init; }
    public DateTime CreatedAt { get; init; }
    public required string GameBuild { get; init; }
    [BsonRepresentation(BsonType.String)] public VersionKind Kind { get; init; }
    public DateTime KindSince { get; init; }
    public bool Pinned { get; init; }
    public long? Progress { get; init; }
}

sealed class HandledDoc
{
    public Guid Id { get; init; }
    public required string By { get; init; }
    public required string What { get; init; }
    public Guid Head { get; init; }
    public Guid? Session { get; init; }
}

/// <summary>One document per world, so every change of a world is a single atomic write.</summary>
sealed class WorldDoc
{
    public Guid Id { get; init; }
    public Guid GroupId { get; init; }
    public required string Name { get; init; }
    public required string NameKey { get; init; }
    public required string Game { get; init; }
    public long Revision { get; init; }
    public Guid Head { get; init; }
    public SessionDoc? Session { get; init; }
    public List<VersionEntry> Versions { get; init; } = [];
    public List<HandledDoc> Handled { get; init; } = [];
}

sealed class FileDoc
{
    public required string Path { get; init; }
    public long Size { get; init; }
    public required string Sha256 { get; init; }
    public List<string> Chunks { get; init; } = [];
}

/// <summary>The files of a version. Written before the world document names it, and never changed.</summary>
sealed class VersionDoc
{
    public Guid Id { get; init; }
    public Guid GroupId { get; init; }
    public Guid WorldId { get; init; }
    public DateTime TouchedAt { get; init; }
    public List<FileDoc> Files { get; init; } = [];
}

sealed class ChunkDoc
{
    /// <summary>Group and hash, so groups never share data.</summary>
    public required string Id { get; init; }
    public Guid GroupId { get; init; }
    public required string Hash { get; init; }
    public int Size { get; init; }
    public DateTime TouchedAt { get; init; }
    public required byte[] Data { get; init; }

    public static string IdOf(Guid group, string hash) => $"{group:N}:{hash}";
}

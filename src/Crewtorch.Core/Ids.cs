namespace Crewtorch.Core;

public readonly record struct WorldId
{
    public WorldId(Guid value) => Value = Ids.NotEmpty(value);
    public Guid Value { get; }
    public static WorldId New() => new(Guid.CreateVersion7());
}

public readonly record struct VersionId
{
    public VersionId(Guid value) => Value = Ids.NotEmpty(value);
    public Guid Value { get; }
    public static VersionId New() => new(Guid.CreateVersion7());
}

public readonly record struct SessionId
{
    public SessionId(Guid value) => Value = Ids.NotEmpty(value);
    public Guid Value { get; }
    public static SessionId New() => new(Guid.CreateVersion7());
}

/// <summary>One start-to-exit of the game.</summary>
public readonly record struct RunId
{
    public RunId(Guid value) => Value = Ids.NotEmpty(value);
    public Guid Value { get; }
    public static RunId New() => new(Guid.CreateVersion7());
}

/// <summary>Created by the client, so a repeated request can be recognised.</summary>
public readonly record struct RequestId
{
    public RequestId(Guid value) => Value = Ids.NotEmpty(value);
    public Guid Value { get; }
    public static RequestId New() => new(Guid.CreateVersion7());
}

public readonly record struct GroupId
{
    public GroupId(Guid value) => Value = Ids.NotEmpty(value);
    public Guid Value { get; }
    public static GroupId New() => new(Guid.CreateVersion7());
}

/// <summary>A SteamID64.</summary>
public readonly record struct SteamId
{
    public const ulong FirstIndividual = 76561197960265728;

    public SteamId(ulong value) => Value = value > FirstIndividual
        ? value
        : throw new ArgumentOutOfRangeException(nameof(value), value, "Not the SteamID64 of a player.");

    public ulong Value { get; }
}

static class Ids
{
    public static Guid NotEmpty(Guid value) =>
        value != Guid.Empty ? value : throw new ArgumentException("An ID must not be empty.", nameof(value));
}

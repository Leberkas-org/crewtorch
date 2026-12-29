using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Crewtorch.Core;

namespace Crewtorch.Protocol;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Snapshot), "snapshot")]
[JsonDerivedType(typeof(GroupChanged), "groupChanged")]
[JsonDerivedType(typeof(GroupRemoved), "groupRemoved")]
[JsonDerivedType(typeof(WorldChanged), "worldChanged")]
[JsonDerivedType(typeof(WorldRemoved), "worldRemoved")]
[JsonDerivedType(typeof(NewerProgressExists), "newerProgressExists")]
[JsonDerivedType(typeof(Ping), "ping")]
[JsonDerivedType(typeof(Pong), "pong")]
[JsonDerivedType(typeof(HostStatus), "hostStatus")]
public abstract record LiveMessage
{
    /// <returns>Null for a message type this version does not know, so the other side can be newer.</returns>
    public static LiveMessage? Read(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json);
        using var document = JsonDocument.ParseValue(ref reader);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String)
            throw new JsonException("A live message needs a type.");
        return Known.Contains(type.GetString()!) ? document.RootElement.Deserialize(ProtocolJson.Default.LiveMessage) : null;
    }

    static readonly ImmutableHashSet<string> Known =
        [.. ProtocolJson.Default.LiveMessage.PolymorphismOptions!.DerivedTypes.Select(t => (string)t.TypeDiscriminator!)];
}

/// <summary>Everything the player can see. Sent first after every connect.</summary>
public sealed record Snapshot(ImmutableList<Group> Groups, ImmutableList<World> Worlds) : LiveMessage;
public sealed record GroupChanged(Group Group) : LiveMessage;
public sealed record GroupRemoved(Guid GroupId) : LiveMessage;
public sealed record WorldChanged(World World) : LiveMessage;
public sealed record WorldRemoved(Guid GroupId, Guid WorldId) : LiveMessage;

/// <summary>Tells the host that somebody wants to push a side copy.</summary>
public sealed record NewerProgressExists(Guid WorldId, Guid VersionId, Player Player) : LiveMessage;
public sealed record Ping : LiveMessage;

public sealed record Pong : LiveMessage;
public sealed record HostStatus(
    Guid WorldId, Guid SessionId, HostActivity Activity, int? Players = null, DateTimeOffset? LastSaveAt = null) : LiveMessage;

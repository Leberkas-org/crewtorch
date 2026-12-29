using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Crewtorch.Client.Files;
using Crewtorch.Games;

namespace Crewtorch.Client.Worlds;

/// <summary>The save the app has put into the game folder, and the last content of it that it knows.</summary>
public sealed record Placed(string FileName, string Hash, Stamp Stamp, SaveInfo Info);

/// <summary>A downloaded and checked version that still has to be placed.</summary>
public sealed record Incoming(Guid VersionId, string Hash, SaveInfo Info, string GameBuild);

/// <summary>One start-to-close of the game. The process tells whether it is still the same one after the app restarts.</summary>
public sealed record Run(Guid Id, string Process);

/// <param name="File">The name of the copy in the outbox.</param>
/// <param name="RequestId">Set when a commit is about to be sent. From then on this save cannot be replaced or changed.</param>
/// <param name="AsSideCopy">Decided together with <paramref name="RequestId"/>.</param>
/// <param name="BasedOn">Decided together with <paramref name="RequestId"/>.</param>
public sealed record Outgoing(
    Guid VersionId, Guid RunId, string File, string Hash, SaveInfo Info, string GameBuild, DateTimeOffset SavedAt,
    Guid? RequestId = null, bool AsSideCopy = false, Guid? BasedOn = null);

/// <summary>A request about hosting whose answer has not arrived yet.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Take), "take")]
[JsonDerivedType(typeof(Replace), "replace")]
[JsonDerivedType(typeof(Return), "return")]
[JsonDerivedType(typeof(Push), "push")]
public abstract record Request(Guid RequestId)
{
    public sealed record Take(Guid RequestId, Guid SessionId, DateTimeOffset AskedAt) : Request(RequestId);
    public sealed record Replace(Guid RequestId, Guid SessionId, DateTimeOffset AskedAt, Guid ExpectedSessionId) : Request(RequestId);
    public sealed record Return(Guid RequestId, Guid SessionId, Guid LastVersionId) : Request(RequestId);
    public sealed record Push(Guid RequestId, Guid VersionId, Guid ExpectedHeadId) : Request(RequestId);
}

/// <summary>A file step that has begun. Written before the first file is touched.</summary>
public enum FileStep { None, Placing, MovingOut }

/// <summary>My progress is safe on the server as a side copy, and I still have to choose.</summary>
public sealed record Choice(Guid VersionId, Guid SeenHeadId);

/// <param name="IsIncomplete">Not a valid save, so it cannot be shared whatever the player says.</param>
public sealed record Doubt(string Reason, Stamp? Stamp, bool IsIncomplete = false);

/// <param name="FileName">The name it had in the game folder, or empty when that file now belongs to the player.</param>
/// <param name="IsGivenUp">The player chose the other version, so it is never offered again.</param>
public sealed record LibraryCopy(Guid VersionId, string FileName, string Hash, SaveInfo Info, string GameBuild, DateTimeOffset SavedAt, DateTimeOffset KeptSince, bool IsGivenUp = false);

/// <summary>Everything this PC knows about one shared world. Written to disk after every change.</summary>
/// <param name="BasedOn">The stored version the local save continues.</param>
public sealed record Notes(Guid WorldId, Guid GroupId, string Game)
{
    public Guid? SessionId { get; init; }
    public Guid? BasedOn { get; init; }
    public Guid? Wanted { get; init; }
    public Incoming? Incoming { get; init; }
    public bool PlaceInOlderGame { get; init; }
    public Placed? Placed { get; init; }

    /// <summary>The name chosen before a file step began.</summary>
    public string? SlotName { get; init; }
    public Run? Run { get; init; }
    public ImmutableList<Outgoing> Queue { get; init; } = [];
    public Request? Pending { get; init; }
    public bool HandBack { get; init; }
    public Choice? Choice { get; init; }
    public Doubt? Doubt { get; init; }
    public Stamp? Accepted { get; init; }
    public FileStep Step { get; init; }
    public LibraryCopy? Library { get; init; }

    /// <summary>The player chose the other version, and the placed save is only waiting to be moved out.</summary>
    public bool IsGivenUp { get; init; }

    /// <summary>Hosting, or something is on its way. An open decision alone is not work.</summary>
    [JsonIgnore]
    public bool IsWorking => SessionId is not null || Pending is not null || !Queue.IsEmpty || Step != FileStep.None;

    /// <summary>Something would be forgotten if this world were ignored.</summary>
    [JsonIgnore]
    public bool IsActive => SessionId is not null || Placed is not null || Pending is not null || Choice is not null || !Queue.IsEmpty
        || Step != FileStep.None || Incoming is not null;
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true, WriteIndented = true, AllowOutOfOrderMetadataProperties = true)]
[JsonSerializable(typeof(Notes))]
sealed partial class NotesJson : JsonSerializerContext;

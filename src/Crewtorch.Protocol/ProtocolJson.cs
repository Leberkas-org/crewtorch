using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Crewtorch.Protocol;

/// <remarks>
/// Optional fields need a default value, so the other side may leave them out. A new enum value is not readable for
/// older apps and needs a higher minimum app version.
/// </remarks>
[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    UseStringEnumConverter = true,
    AllowOutOfOrderMetadataProperties = true,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(ExchangeCode))]
[JsonSerializable(typeof(SetDisplayName))]
[JsonSerializable(typeof(CreateGroup))]
[JsonSerializable(typeof(AddMember))]
[JsonSerializable(typeof(SetRole))]
[JsonSerializable(typeof(UseInvite))]
[JsonSerializable(typeof(FindMissingChunks))]
[JsonSerializable(typeof(FileEntry))]
[JsonSerializable(typeof(VersionUpload))]
[JsonSerializable(typeof(AddWorld))]
[JsonSerializable(typeof(RenameWorld))]
[JsonSerializable(typeof(TakeHostingRequest))]
[JsonSerializable(typeof(TakeOverRequest))]
[JsonSerializable(typeof(EndSessionRequest))]
[JsonSerializable(typeof(HandBackRequest))]
[JsonSerializable(typeof(CommitRunRequest))]
[JsonSerializable(typeof(CommitSideCopyRequest))]
[JsonSerializable(typeof(PushSideCopyRequest))]
[JsonSerializable(typeof(RestoreRequest))]
[JsonSerializable(typeof(SetPinnedRequest))]
[JsonSerializable(typeof(DeleteVersionRequest))]
[JsonSerializable(typeof(ServerInfo))]
[JsonSerializable(typeof(SignedIn))]
[JsonSerializable(typeof(Me))]
[JsonSerializable(typeof(Device))]
[JsonSerializable(typeof(Player))]
[JsonSerializable(typeof(Member))]
[JsonSerializable(typeof(Group))]
[JsonSerializable(typeof(Invite))]
[JsonSerializable(typeof(MissingChunks))]
[JsonSerializable(typeof(Version))]
[JsonSerializable(typeof(Hosting))]
[JsonSerializable(typeof(World))]
[JsonSerializable(typeof(Done))]
[JsonSerializable(typeof(Problem))]
[JsonSerializable(typeof(ImmutableList<Device>))]
[JsonSerializable(typeof(ImmutableList<Group>))]
[JsonSerializable(typeof(ImmutableList<World>))]
[JsonSerializable(typeof(ImmutableList<Version>))]
[JsonSerializable(typeof(LiveMessage))]
public sealed partial class ProtocolJson : JsonSerializerContext;

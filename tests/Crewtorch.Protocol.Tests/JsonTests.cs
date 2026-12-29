using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Crewtorch.Core;

namespace Crewtorch.Protocol.Tests;

public class JsonTests
{
    public static TheoryData<Type> Records => [.. typeof(ProtocolJson).Assembly.GetExportedTypes()
        .Where(t => t is { IsClass: true, IsAbstract: false } && t != typeof(ProtocolJson))];

    [Theory]
    [MemberData(nameof(Records))]
    public void Every_record_survives_a_round_trip_and_ignores_unknown_fields(Type type)
    {
        var info = ProtocolJson.Default.GetTypeInfo(type.IsAssignableTo(typeof(LiveMessage)) ? typeof(LiveMessage) : type)!;
        var json = JsonSerializer.SerializeToNode(Fill(type), info)!.AsObject();
        var sent = json.DeepClone();
        foreach (var property in type.GetProperties().Where(p => p.GetMethod!.IsPublic))
            Assert.True(json.ContainsKey(JsonNamingPolicy.CamelCase.ConvertName(property.Name)), property.Name);

        json["addedLater"] = new JsonObject { ["x"] = 1 };
        var read = JsonSerializer.Deserialize(json.ToJsonString(), info)!;
        Assert.IsType(type, read);
        var again = JsonSerializer.SerializeToNode(read, info);
        Assert.True(JsonNode.DeepEquals(sent, again), $"{sent}\n{again}");
    }

    [Fact]
    public void Missing_required_field_is_refused() =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("{}", ProtocolJson.Default.TakeHostingRequest));

    [Fact]
    public void Unknown_live_message_is_skipped()
    {
        Assert.Null(LiveMessage.Read("""{"type":"fromTheFuture"}"""u8));
        Assert.IsType<Ping>(LiveMessage.Read("""{"later":1,"type":"ping"}"""u8));
        Assert.ThrowsAny<JsonException>(() => LiveMessage.Read("[]"u8));
    }

    [Fact]
    public void Enums_are_sent_by_name() =>
        Assert.Contains("\"Playing\"", JsonSerializer.Serialize<LiveMessage>(
            new HostStatus(Guid.NewGuid(), Guid.NewGuid(), HostActivity.Playing), ProtocolJson.Default.LiveMessage));

    static object Fill(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string)) return "text ü";
        if (type == typeof(Guid)) return Guid.NewGuid();
        if (type == typeof(bool)) return true;
        if (type == typeof(int)) return 7;
        if (type == typeof(long)) return 5_000_000_000L;
        if (type == typeof(DateTimeOffset)) return new DateTimeOffset(2027, 1, 2, 3, 4, 5, TimeSpan.Zero);
        if (type.IsEnum) return Enum.GetValues(type).GetValue(1)!;
        if (type.IsAssignableTo(typeof(IEnumerable)))
        {
            var item = type.GetGenericArguments()[0];
            var empty = type.GetField("Empty", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            return type.GetMethod("Add", [item])!.Invoke(empty, [Fill(item)])!;
        }
        var constructor = type.GetConstructors().MaxBy(c => c.GetParameters().Length)!;
        return constructor.Invoke([.. constructor.GetParameters().Select(p => Fill(p.ParameterType))]);
    }
}

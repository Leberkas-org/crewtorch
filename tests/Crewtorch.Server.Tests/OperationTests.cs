using System.Net;
using Crewtorch.Protocol;
using Crewtorch.Server.Data;
using Crewtorch.Server.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;
using Testcontainers.MongoDb;

namespace Crewtorch.Server.Tests;

public class SettingsTests
{
    static ServerSettings Read(params (string Name, string Value)[] changed)
    {
        var values = new Dictionary<string, string?>
        {
            ["CREWTORCH_PUBLIC_URL"] = "https://crew.example/",
            ["CREWTORCH_MONGODB"] = "mongodb://db",
            ["CREWTORCH_SERVER_ADMINS"] = "76561198000000001, 76561198000000002",
        };
        foreach (var (name, value) in changed) values["CREWTORCH_" + name] = value;
        return ServerSettings.Read(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
    }

    [Fact]
    public void Defaults_are_as_documented()
    {
        var settings = Read();
        Assert.Equal("https://crew.example", settings.PublicUrl);
        Assert.Equal((10, 30), (settings.Retention.Runs, settings.Retention.SideCopyDays));
        Assert.Equal((1L << 30, 20L << 30), (settings.MaxVersionBytes, settings.GroupLimitBytes));
        Assert.Equal(2, settings.ServerAdmins.Count);
        Assert.False(settings.AnyoneCanCreateGroups);
    }

    [Theory]
    [InlineData("PUBLIC_URL", "")]
    [InlineData("PUBLIC_URL", "crew.example")]
    [InlineData("MONGODB", " ")]
    [InlineData("SERVER_ADMINS", "")]
    [InlineData("SERVER_ADMINS", "christian")]
    [InlineData("KEEP_RUNS", "0")]
    [InlineData("GROUP_LIMIT_MB", "-5")]
    [InlineData("MINIMUM_APP_VERSION", "new")]
    [InlineData("TRUSTED_PROXIES", "traefik")]
    [InlineData("IMPRINT", "https://")]
    [InlineData("IMPRINT", "https://anna.example/my imprint")]
    [InlineData("PRIVACY", "http://?")]
    public void Wrong_setting_is_named(string name, string value) =>
        Assert.Contains("CREWTORCH_" + name, Assert.Throws<InvalidSettingException>(() => Read((name, value))).Message);

    [Theory]
    [InlineData("IMPRINT")]
    [InlineData("PRIVACY")]
    public void Page_of_the_owner_is_a_text_or_an_address(string name)
    {
        OwnerPage? Page(string value) => name == "IMPRINT" ? Read((name, value)).Imprint : Read((name, value)).Privacy;
        Assert.Null(Page(" "));
        Assert.Equal(new(null, "Anna\nRoad 1\n\n1010 Town"), Page("Anna\\nRoad 1\r\n\n1010 Town "));
        Assert.Equal(new(new("https://anna.example/imprint"), null), Page("https://anna.example/imprint"));
        Assert.Equal(new(null, "See https://anna.example"), Page("See https://anna.example"));
    }
}

public class OperationTests(Mongo mongo) : IClassFixture<Mongo>
{
    [Fact]
    public async Task Server_is_healthy_and_can_start_twice_on_the_same_data()
    {
        using var first = new TestServer(mongo.ConnectionString);
        Assert.Equal(HttpStatusCode.OK, (await first.CreateClient().GetAsync("/health")).StatusCode);
        using var second = new TestServer(mongo.ConnectionString) { DatabaseName = first.DatabaseName };
        Assert.Equal(HttpStatusCode.OK, (await second.CreateClient().GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task Health_check_fails_without_the_database()
    {
        await using var own = new MongoDbBuilder(Mongo.Image).Build();
        await own.StartAsync();
        using var server = new TestServer(own.GetConnectionString());
        var client = server.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        await own.StopAsync();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task Log_never_contains_secrets()
    {
        using var server = new TestServer(mongo.ConnectionString);
        var (anna, _, _, group) = await server.Friends();
        var invite = await anna.Post<Invite>($"/v1/groups/{group}/invites");
        var code = invite.Url.Split('#')[1];

        // Data the server cannot read causes an error with a valid token.
        await server.Db.Groups.Database.GetCollection<MongoDB.Bson.BsonDocument>("groups")
            .UpdateOneAsync(_ => true, Builders<MongoDB.Bson.BsonDocument>.Update.Set("Members", "broken"));
        await anna.Refused(Codes.TryAgain, HttpMethod.Post, $"/v1/invites/use", new UseInvite(code));

        Assert.Contains(server.Log, line => line.StartsWith("Error"));
        Assert.DoesNotContain(server.Log, line => line.Contains(anna.Token) || line.Contains(code));
    }

    [Fact]
    public async Task Data_check_names_a_damaged_version()
    {
        using var server = new TestServer(mongo.ConnectionString);
        var (anna, _, _, group) = await server.Friends();
        await anna.AddWorld(group, "Whole", "a");
        var broken = await anna.AddWorld(group, "Broken", "b");
        var check = server.Services.GetRequiredService<DataCheck>();
        Assert.True(await check.Run(TextWriter.Null, default));

        await server.Db.Chunks.DeleteOneAsync(c => c.Hash == broken.Head.Files[0].Chunks[0]);
        var output = new StringWriter();
        Assert.False(await check.Run(output, default));
        Assert.Contains("\"Broken\"", output.ToString());
        Assert.Contains(broken.Head.Id.ToString(), output.ToString());
        Assert.DoesNotContain("\"Whole\"", output.ToString());
    }

    [Fact]
    public async Task Old_app_can_finish_but_not_start()
    {
        using var server = new TestServer(mongo.ConnectionString);
        var (anna, ben, _, group) = await server.Friends();
        var world = await anna.AddWorld(group);
        var session = await ben.Host(world);

        using var updated = new TestServer(mongo.ConnectionString, ("CREWTORCH_MINIMUM_APP_VERSION", "2.0")) { DatabaseName = server.DatabaseName };
        var old = await updated.SignIn(TestServer.Ben);
        var last = await old.Play(world, session, world.Head.Id, "last save");
        await old.SideCopy(world, last, "side");
        await old.HandBack(world, session, last);
        await old.PostRefused(Codes.AppTooOld, $"{Friend.Url(world)}/host", new TakeHostingRequest(Guid.NewGuid(), Guid.NewGuid()));
    }
}

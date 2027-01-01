using System.Net;
using System.Security.Cryptography;
using Crewtorch.Protocol;
using Crewtorch.Server.Pictures;
using Crewtorch.Server.Storage;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace Crewtorch.Server.Tests;

public sealed class PictureTests(Mongo mongo) : IClassFixture<Mongo>, IDisposable
{
    readonly TestServer server = new(mongo.ConnectionString);
    FakeSteam Steam => server.Steam;
    static readonly byte[] First = FakeSteam.Landscape, Second = [.. FakeSteam.Landscape, 1];

    public void Dispose() => server.Dispose();

    static string Hash(byte[] image) => Convert.ToHexStringLower(SHA256.HashData(image));

    static async Task<string?> PictureOf(Friend asking, ulong player) =>
        (await asking.Get<System.Collections.Immutable.ImmutableList<Group>>("/v1/groups")).SelectMany(g => g.Members).First(m => m.Player.SteamId == player.ToString()).Player.Picture;

    static Task Shows(Friend asking, ulong player, byte[]? image) =>
        Patient.Until(async () => await PictureOf(asking, player) == (image is null ? null : Hash(image)), image is null ? "no picture" : "the picture");

    Task Looked(ulong player, int times) =>
        Patient.Until(() => Task.FromResult(Steam.PictureRequests.Count(r => r.AbsolutePath.Contains(player.ToString())) == times), $"{times} looks");

    void NextDay() => server.Clock.Advance(TimeSpan.FromHours(26));

    /// <summary>Players are looked at one after another, so everybody who was waiting had their turn before Cleo.</summary>
    async Task EverybodyHadATurn()
    {
        int Looks() => Steam.PictureRequests.Count(r => r.AbsolutePath.Contains(TestServer.Cleo.ToString()));
        var before = Looks();
        server.Services.GetRequiredService<PictureService>().LookSoon(new(TestServer.Cleo), always: true);
        await Patient.Until(() => Looks() > before, "Cleo's turn");
    }

    [Fact]
    public async Task Crew_sees_the_picture_soon_after_signing_in()
    {
        Steam.Show(TestServer.Ben, First);
        var (anna, _, cleo, _) = await server.Friends();
        using var live = await cleo.Connect();
        await live.Next<Snapshot>(m => m.Groups.Single().Members.Single(x => x.Player.SteamId == TestServer.Ben.ToString()).Player.Picture == Hash(First));

        var answer = await anna.Http.GetAsync($"/v1/pictures/{Hash(First)}");
        Assert.Equal(First, await answer.Content.ReadAsByteArrayAsync());
        Assert.Equal("image/png", answer.Content.Headers.ContentType!.MediaType);
        Assert.Null(await PictureOf(anna, TestServer.Admin));
    }

    [Fact]
    public async Task Picture_is_only_for_signed_in_players()
    {
        Steam.Show(TestServer.Ben, First);
        var (anna, _, _, _) = await server.Friends();
        await Shows(anna, TestServer.Ben, First);
        Assert.Equal(HttpStatusCode.Unauthorized, (await server.Browser().GetAsync($"/v1/pictures/{Hash(First)}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anna.Http.GetAsync($"/v1/pictures/{Hash(Second)}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anna.Http.GetAsync("/v1/pictures/nonsense")).StatusCode);
    }

    [Fact]
    public async Task Member_who_never_signed_in_has_a_picture()
    {
        Steam.Show(TestServer.Ben, First);
        var anna = await server.SignIn(TestServer.Admin);
        var group = await anna.Post<Group>("/v1/groups", new CreateGroup("Diggers"));
        await anna.Post<Group>($"/v1/groups/{group.Id}/members", new AddMember(TestServer.Ben.ToString()));
        await Shows(anna, TestServer.Ben, First);
    }

    [Fact]
    public async Task Changed_picture_is_found_a_day_later()
    {
        Steam.Show(TestServer.Ben, First);
        var (anna, _, _, _) = await server.Friends();
        await Shows(anna, TestServer.Ben, First);
        Steam.Show(TestServer.Ben, Second);
        server.Clock.Advance(TimeSpan.FromHours(3));
        await EverybodyHadATurn();
        Assert.Equal(Hash(First), await PictureOf(anna, TestServer.Ben));
        NextDay();
        await Shows(anna, TestServer.Ben, Second);
    }

    [Fact]
    public async Task Earlier_picture_stays_while_steam_fails()
    {
        Steam.Show(TestServer.Ben, First);
        var (anna, _, _, _) = await server.Friends();
        await Shows(anna, TestServer.Ben, First);
        await Looked(TestServer.Ben, 1);
        Steam.OnPicture = _ => Task.FromResult<HttpResponseMessage?>(new(HttpStatusCode.InternalServerError));
        NextDay();
        await Looked(TestServer.Ben, 2);
        server.Clock.Advance(TimeSpan.FromHours(3));
        await EverybodyHadATurn();
        await Looked(TestServer.Ben, 2); // And not once an hour.
        Assert.Equal(Hash(First), await PictureOf(anna, TestServer.Ben));
    }

    [Fact]
    public async Task Standard_picture_counts_as_none()
    {
        Steam.Show(TestServer.Ben, First);
        var (anna, _, _, _) = await server.Friends();
        await Shows(anna, TestServer.Ben, First);
        Steam.Profiles[TestServer.Ben] = "https://avatars.akamai.steamstatic.com/fef49e7fa7e1997310d705b2a6158ff8dc1cdfeb_full.jpg";
        NextDay();
        await Shows(anna, TestServer.Ben, null);
    }

    [Fact]
    public async Task Steam_is_left_alone_for_an_hour_after_it_refused()
    {
        var (anna, _, _, _) = await server.Friends();
        await Patient.Until(() => Task.FromResult(Steam.PictureRequests.Count == 3), "everybody was looked up");
        Steam.Show(TestServer.Ben, First);
        Steam.OnPicture = _ => Task.FromResult<HttpResponseMessage?>(new(HttpStatusCode.TooManyRequests));
        server.Clock.Advance(TimeSpan.FromHours(25));
        await Patient.Until(() => Task.FromResult(Steam.PictureRequests.Count == 4), "one more request");
        await Task.Delay(1500); // A slow machine cannot fail here. It only sees less.
        Assert.Equal(4, Steam.PictureRequests.Count);

        Steam.OnPicture = _ => Task.FromResult<HttpResponseMessage?>(null);
        server.Clock.Advance(TimeSpan.FromHours(3));
        await Shows(anna, TestServer.Ben, First);
    }

    [Fact]
    public async Task Signing_in_does_not_wait_for_steam()
    {
        var never = new TaskCompletionSource<HttpResponseMessage?>();
        Steam.OnPicture = _ => never.Task;
        var friends = server.Friends();
        Assert.Same(friends, await Task.WhenAny(friends, Task.Delay(Patient.Longest)));
        await friends;
        never.SetResult(null);
    }

    [Fact]
    public async Task Pictures_of_players_without_a_crew_are_removed()
    {
        Steam.Show(TestServer.Ben, First);
        Steam.Show(TestServer.Cleo, Second);
        var (anna, _, _, group) = await server.Friends();
        await Shows(anna, TestServer.Ben, First);
        await Shows(anna, TestServer.Cleo, Second);
        await anna.Delete($"/v1/groups/{group}/members/{TestServer.Ben}");
        await server.Services.GetRequiredService<Housekeeping>().Run(default);
        Assert.Equal(HttpStatusCode.NotFound, (await anna.Http.GetAsync($"/v1/pictures/{Hash(First)}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anna.Http.GetAsync($"/v1/pictures/{Hash(Second)}")).StatusCode);
    }
}

public sealed class SteamPicturesTests
{
    readonly FakeSteam steam = new();

    Task<(Look Look, byte[]? Image)> Find() => new SteamPictures(new(steam)).Find(new(TestServer.Ben), default);

    [Fact]
    public async Task Picture_is_found_by_the_id_alone()
    {
        steam.Show(TestServer.Ben, FakeSteam.Landscape);
        var (look, image) = await Find();
        Assert.Equal(Look.Found, look);
        Assert.Equal(FakeSteam.Landscape, image);
        Assert.Equal("https://steamcommunity.com/profiles/76561198000000002/?xml=1", steam.PictureRequests.First().ToString());
    }

    [Theory]
    [InlineData("https://example.com/a.jpg")]
    [InlineData("https://steamstatic.com.example.com/a.jpg")]
    [InlineData("https://examplesteamstatic.com/a.jpg")]
    [InlineData("http://avatars.fastly.steamstatic.com/a.jpg")]
    [InlineData("file:///etc/passwd")]
    [InlineData("nonsense")]
    public async Task Nothing_is_loaded_from_elsewhere(string url)
    {
        steam.Profiles[TestServer.Ben] = url;
        steam.Files[url] = FakeSteam.Landscape;
        Assert.Equal(Look.Failed, (await Find()).Look);
        Assert.Single(steam.PictureRequests);
    }

    [Fact]
    public async Task Too_large_or_no_image_is_refused()
    {
        steam.Show(TestServer.Ben, [.. FakeSteam.Landscape, .. new byte[256 * 1024]]);
        Assert.Equal(Look.Failed, (await Find()).Look);
        steam.Show(TestServer.Ben, "<html>"u8.ToArray());
        Assert.Equal(Look.Failed, (await Find()).Look);
    }

    [Fact]
    public async Task Strange_answers_are_no_error()
    {
        Assert.Equal(Look.Failed, (await Find()).Look); // Without a profile.
        foreach (var text in new[] { "", "<html><body>Sorry!<br></body></html>", "<!DOCTYPE a [<!ENTITY b \"c\">]><profile>&b;</profile>", "<profile><steamID64>1</steamID64></profile>" })
        {
            steam.OnPicture = _ => Task.FromResult<HttpResponseMessage?>(new(HttpStatusCode.OK) { Content = new StringContent(text) });
            Assert.Equal(Look.Failed, (await Find()).Look);
        }
        steam.OnPicture = _ => throw new HttpRequestException("No network.");
        Assert.Equal(Look.Failed, (await Find()).Look);
        steam.OnPicture = _ => Task.FromResult<HttpResponseMessage?>(new(HttpStatusCode.Redirect) { Headers = { Location = new("https://example.com") } });
        Assert.Equal(Look.Failed, (await Find()).Look);
        foreach (var status in new[] { HttpStatusCode.TooManyRequests, HttpStatusCode.Forbidden })
        {
            steam.OnPicture = _ => Task.FromResult<HttpResponseMessage?>(new(status));
            Assert.Equal(Look.Refused, (await Find()).Look);
        }
    }
}

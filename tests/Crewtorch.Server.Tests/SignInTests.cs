using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Json;
using Crewtorch.Protocol;
using Crewtorch.Server.Auth;
using Microsoft.AspNetCore.WebUtilities;

namespace Crewtorch.Server.Tests;

public sealed class SignInTests(Mongo mongo) : IClassFixture<Mongo>, IDisposable
{
    const string Secret = "secret of the app";
    readonly TestServer server = new(mongo.ConnectionString);

    public void Dispose() => server.Dispose();

    async Task<(string State, Dictionary<string, string?> Answer)> OnSteamsPage(HttpClient browser, ulong player = TestServer.Ben)
    {
        var start = await browser.GetAsync($"/v1/auth/start?challenge={Secrets.Hash(Secret)}&port=50000");
        Assert.StartsWith("https://steamcommunity.com/openid/login?", start.Headers.Location!.ToString());
        return (TestServer.StateOf(start.Headers.Location), FakeSteam.SignIn(start.Headers.Location.ToString(), player));
    }

    static Task<HttpResponseMessage> Return(HttpClient browser, string state, Dictionary<string, string?> answer) =>
        browser.GetAsync(QueryHelpers.AddQueryString("/v1/auth/callback?state=" + state, answer));

    static async Task<string> Code(HttpClient browser, string state, Dictionary<string, string?> answer)
    {
        var back = await Return(browser, state, answer);
        Assert.StartsWith("http://127.0.0.1:50000/?code=", back.Headers.Location!.ToString());
        return back.Headers.Location.Query["?code=".Length..];
    }

    static Task<HttpResponseMessage> Exchange(HttpClient browser, string code, string secret = Secret) =>
        browser.PostAsJsonAsync("/v1/auth/token", new ExchangeCode(code, secret, "PC"), ProtocolJson.Default.ExchangeCode);

    [Fact]
    public async Task Sign_in_gives_a_token_for_the_confirmed_player()
    {
        var ben = await server.SignIn(TestServer.Ben);
        var me = await ben.Get<Me>("/v1/me");
        Assert.Equal(new(TestServer.Ben.ToString(), false), me);
        await ben.Put("/v1/me", new SetDisplayName("  Ben "));
        Assert.Equal("Ben", (await ben.Get<Me>("/v1/me")).DisplayName);
        Assert.Equal("Ben", (await server.SignIn(TestServer.Ben)).Http is not null ? (await ben.Get<Me>("/v1/me")).DisplayName : null);
        Assert.True(await (await server.SignIn(TestServer.Admin)).Get<Me>("/v1/me") is { IsServerAdmin: true, CanCreateGroups: true });
    }

    [Theory]
    [InlineData("openid.claimed_id", "https://steamcommunity.com/openid/id/76561198000000001")]
    [InlineData("openid.identity", "https://steamcommunity.com/openid/id/76561198000000001")]
    [InlineData("openid.op_endpoint", "https://evil.example/openid/login")]
    [InlineData("openid.return_to", "https://evil.example/v1/auth/callback?state=x")]
    [InlineData("openid.sig", "AAAA")]
    [InlineData("openid.signed", "signed,op_endpoint")]
    [InlineData("openid.mode", "cancel")]
    public async Task Changed_answer_is_refused(string field, string value)
    {
        var browser = server.Browser();
        var (state, answer) = await OnSteamsPage(browser);
        answer[field] = value;
        Assert.Equal(HttpStatusCode.BadRequest, (await Return(browser, state, answer)).StatusCode);
    }

    [Fact]
    public async Task Answer_for_another_sign_in_is_refused()
    {
        var browser = server.Browser();
        var (_, answer) = await OnSteamsPage(browser);
        var (otherState, _) = await OnSteamsPage(browser);
        Assert.Equal(HttpStatusCode.BadRequest, (await Return(browser, otherState, answer)).StatusCode);
        Assert.Equal(0, server.Steam.Checks);
    }

    [Fact]
    public async Task Answers_and_codes_work_once()
    {
        var browser = server.Browser();
        var (state, answer) = await OnSteamsPage(browser);
        var code = await Code(browser, state, answer);
        Assert.Equal(HttpStatusCode.BadRequest, (await Return(browser, state, answer)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Exchange(browser, code)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Exchange(browser, code)).StatusCode);
    }

    [Fact]
    public async Task Code_needs_the_secret_of_the_starting_app()
    {
        var browser = server.Browser();
        var (state, answer) = await OnSteamsPage(browser);
        Assert.Equal(HttpStatusCode.BadRequest, (await Exchange(browser, await Code(browser, state, answer), "guess")).StatusCode);
    }

    [Fact]
    public async Task Sign_in_and_code_expire()
    {
        var browser = server.Browser();
        var (state, answer) = await OnSteamsPage(browser);
        var code = await Code(browser, state, answer);
        server.Clock.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(HttpStatusCode.BadRequest, (await Exchange(browser, code)).StatusCode);

        (state, answer) = await OnSteamsPage(browser);
        server.Clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal(HttpStatusCode.BadRequest, (await Return(browser, state, answer)).StatusCode);
    }

    [Theory]
    [InlineData("challenge=short&port=50000")]
    [InlineData("port=50000")]
    [InlineData("challenge=9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08&port=80")]
    public async Task Wrong_start_is_refused(string query) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await server.Browser().GetAsync("/v1/auth/start?" + query)).StatusCode);

    [Fact]
    public async Task Revoked_device_is_refused_and_disconnected()
    {
        var pc = await server.SignIn(TestServer.Ben);
        var laptop = await server.SignIn(TestServer.Ben);
        using var live = await laptop.Connect();
        await live.Next<Snapshot>();

        var devices = await pc.Get<ImmutableList<Device>>("/v1/devices");
        Assert.Equal(2, devices.Count);
        await pc.Delete("/v1/devices/" + devices.Single(d => !d.IsThisDevice).Id);
        await live.Closed();
        await laptop.Refused(Codes.SignInFailed, HttpMethod.Get, "/v1/me");
        await pc.Get<Me>("/v1/me");

        var stranger = await server.SignIn(TestServer.Cleo);
        await stranger.Refused(Codes.NotFound, HttpMethod.Delete, "/v1/devices/" + devices.Single(d => d.IsThisDevice).Id);
    }

    [Fact]
    public async Task Token_is_stored_only_as_a_hash()
    {
        var ben = await server.SignIn(TestServer.Ben);
        var stored = await MongoDB.Driver.IAsyncCursorSourceExtensions.SingleAsync(
            MongoDB.Driver.IMongoCollectionExtensions.Find(server.Db.Devices, _ => true));
        Assert.NotEqual(ben.Token, stored.TokenHash);
        Assert.Equal(Secrets.Hash(ben.Token), stored.TokenHash);
    }

    [Fact]
    public async Task Too_many_attempts_are_refused()
    {
        var browser = server.Browser();
        var answers = new List<HttpStatusCode>();
        for (var i = 0; i <= AuthRoutes.AttemptsPerMinute; i++) answers.Add((await browser.GetAsync("/v1/auth/callback?state=x")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, answers[^1]);
        Assert.Equal(HttpStatusCode.BadRequest, answers[0]);
    }
}

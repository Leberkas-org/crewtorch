using System.Net;
using System.Net.Sockets;
using Akka.Actor;
using Akka.Streams;
using Crewtorch.Client.Files;
using Crewtorch.Client.Server;
using Crewtorch.Protocol;
using Crewtorch.Server.Tests;
using Microsoft.AspNetCore.WebUtilities;

namespace Crewtorch.Client.Tests;

public sealed class SignInTests(Mongo mongo) : IClassFixture<Mongo>
{
    [Fact]
    public async Task Browser_signs_the_app_in_and_wrong_codes_do_not_matter()
    {
        await using var server = new TestServer(mongo.ConnectionString);
        using var api = new ServerApi(new("http://localhost"), null, server.Server.CreateHandler());
        using var local = new HttpClient();
        var pages = new List<string>();
        var browsing = Task.CompletedTask;
        var signedIn = await SteamSignIn.Run(api, "Anna's PC", page => browsing = Task.Run(async () =>
        {
            var port = QueryHelpers.ParseQuery(page.Query)["port"];
            local.DefaultRequestHeaders.Add("Accept-Language", "de-DE,en;q=0.5");
            pages.Add(await local.GetStringAsync($"http://127.0.0.1:{port}/?code=wrong"));
            local.DefaultRequestHeaders.Remove("Accept-Language");
            using (var noise = new TcpClient("127.0.0.1", int.Parse(port!))) noise.GetStream().Write("GET /favicon.ico HTTP/1.1\r\n\r\n"u8);
            var browser = server.Browser();
            var steam = (await browser.GetAsync(page.PathAndQuery)).Headers.Location!;
            var back = await browser.GetAsync(QueryHelpers.AddQueryString("/v1/auth/callback?state=" + TestServer.StateOf(steam),
                FakeSteam.SignIn(steam.ToString(), TestServer.Admin)));
            pages.Add(await local.GetStringAsync(back.Headers.Location));
        }), Patient.Token);
        await browsing;

        Assert.Equal(TestServer.Admin.ToString(), signedIn.SteamId);
        Assert.Equal(WebPage.SignInFailed("de").Html, pages[0]);
        Assert.Equal(WebPage.SignInWorked("en").Html, pages[1]);
        using var me = new ServerApi(new("http://localhost"), signedIn.Token, server.Server.CreateHandler());
        Assert.True((await me.Me()).IsServerAdmin);

        var root = Directory.CreateTempSubdirectory("crewtorch-account-").FullName;
        using (var folder = new ClientFolder(root))
        {
            if (!OperatingSystem.IsWindows()) return;
            Assert.Null(folder.SignedIn());
            folder.Remember(new("https://crew.example"), signedIn);
            Assert.Equal((new Uri("https://crew.example"), signedIn.Token), (folder.SignedIn()!.Value.Server, folder.SignedIn()!.Value.Token));
            Assert.DoesNotContain(signedIn.Token, File.ReadAllText(Path.Combine(root, "account.json")));
            Assert.Throws<IOException>(() => new ClientFolder(root));
        }
        Directory.Delete(root, true);
    }
}

public sealed class TransferTests(Mongo mongo) : IClassFixture<Mongo>, IDisposable
{
    readonly ActorSystem system = ActorSystem.Create("transfers");
    readonly string root = Directory.CreateTempSubdirectory("crewtorch-transfers-").FullName;

    public void Dispose()
    {
        system.Dispose();
        Directory.Delete(root, true);
    }

    [Fact]
    public async Task Dropped_connections_never_send_a_stored_part_twice()
    {
        await using var server = new TestServer(mongo.ConnectionString);
        var (anna, _, _, group) = await server.Friends();
        var cable = new Cable(server.Server.CreateHandler());
        using var api = new ServerApi(new("http://localhost"), anna.Token, cable);
        var transfers = new Transfers(system.Materializer());
        var content = new byte[5 * Transfers.ChunkSize + 123];
        new Random(1).NextBytes(content);
        var path = Path.Combine(root, "a.save");
        File.WriteAllBytes(path, content);
        var entry = Transfers.Describe(path, "valley.save");
        Assert.Equal(6, entry.Chunks.Count);

        var puts = 0;
        cable.Fails = r => r.Method == HttpMethod.Put && Interlocked.Increment(ref puts) % 3 == 0;
        var progress = new List<double>();
        for (var attempt = 0; ; attempt++)
        {
            Assert.True(attempt < 10);
            try
            {
                await transfers.Upload(api, group, path, entry, progress.Add, default);
                break;
            }
            catch (ServerUnreachableException)
            {
                // The parts beside the failed one still arrive. Only after that it is known what is missing.
                await Task.Delay(200);
                await Patient.Until(() => cable.Running == 0, "the other parts are stored");
            }
        }
        Assert.Equal(1, progress[^1]);
        var stored = cable.Sent.Where(s => s.StartsWith("PUT")).ToList();
        Assert.Equal(6, stored.Count);
        Assert.Equal(6, stored.Distinct().Count());

        var target = Path.Combine(root, "b.save");
        cable.Fails = r => r.RequestUri!.AbsolutePath.EndsWith(entry.Chunks[4]);
        await Assert.ThrowsAsync<ServerUnreachableException>(() => transfers.Download(api, group, entry, target, _ => { }, default));
        Assert.Equal([path], Directory.EnumerateFiles(root));
        cable.Fails = _ => false;
        await transfers.Download(api, group, entry, target, _ => { }, default);
        Assert.Equal(content, File.ReadAllBytes(target));

        // The parts are right, but they are not the file that was promised.
        await Assert.ThrowsAsync<ServerUnreachableException>(() =>
            transfers.Download(api, group, entry with { Sha256 = new('0', 64) }, target + "2", _ => { }, default));
        if (!OperatingSystem.IsWindows()) return; // Elsewhere an empty file can be larger than the disk.
        // Far larger than any disk.
        var full = await Assert.ThrowsAnyAsync<IOException>(() => transfers.Download(api, group, entry with { Size = 1L << 43 }, target + "2", _ => { }, default));
        Assert.True(SaveFollower.IsDiskFull(full), $"{full.HResult:x} {full.Message}");
        Assert.Equal(2, Directory.EnumerateFiles(root).Count());
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway, "text/html", "<html>")]
    [InlineData(HttpStatusCode.OK, "text/html", "<html>")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "application/problem+json", """{"title":"Later","status":503,"code":"TryAgain"}""")]
    public async Task Answers_of_a_proxy_mean_try_again(HttpStatusCode status, string type, string body)
    {
        using var api = new ServerApi(new("http://localhost"), "x", new Answers(status, type, body));
        await Assert.ThrowsAsync<ServerUnreachableException>(() => api.Me());
    }

    sealed class Answers(HttpStatusCode status, string type, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, null, type) });
    }
}

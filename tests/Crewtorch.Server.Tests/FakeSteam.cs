using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace Crewtorch.Server.Tests;

/// <summary>Answers like Steam: it confirms only what it signed itself, and only once.</summary>
sealed class FakeSteam : HttpMessageHandler
{
    readonly HashSet<string> confirmed = [];
    public int Checks { get; private set; }

    /// <summary>A small landscape.</summary>
    public static readonly byte[] Landscape = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAADAAAAAwCAIAAADYYG7QAAAAy0lEQVR42u3OsQ2DQAyF4TdUhsgMKFUGoGYI6oyWKZggTVKchE4HZxtythFY+sv3pA9TPxwqBChAAToB6PvuUv6gmZLnBlrVsCbYa2jTNUCshjAFiAV9Xr1GrKZ2vAyINhEvRVDNRF90QQVLMrYAbSpAXqDHMKb8QTMlzwe0StnKgg1FzoIlRcKCPYVmwYtSY8GXsmRBTrk973lKLB5UOJYZgViHkgz/O9rK0NDRRAYlym6ZEUguswaxMjdQTeYPKmQHAqUCFKAAaYN+188pJG8/OuAAAAAASUVORK5CYII=");

    /// <summary>The address of the picture on the public page of a player. Whoever is missing has no page.</summary>
    public ConcurrentDictionary<ulong, string> Profiles { get; } = [];
    public ConcurrentDictionary<string, byte[]> Files { get; } = [];
    public ConcurrentQueue<Uri> PictureRequests { get; } = [];

    /// <summary>Takes the place of the answer to a request about pictures.</summary>
    public Func<Uri, Task<HttpResponseMessage?>> OnPicture { get; set; } = _ => Task.FromResult<HttpResponseMessage?>(null);

    public void Show(ulong player, byte[] image)
    {
        var url = $"https://avatars.fastly.steamstatic.com/{Convert.ToHexStringLower(SHA1.HashData(image))}_full.jpg";
        Files[url] = image;
        Profiles[player] = url;
    }

    async Task<HttpResponseMessage> AnswerPicture(Uri asked)
    {
        PictureRequests.Enqueue(asked);
        if (await OnPicture(asked) is { } other) return other;
        if (Files.TryGetValue(asked.ToString(), out var image)) return new(HttpStatusCode.OK) { Content = new ByteArrayContent(image) };
        if (asked.Host != "steamcommunity.com") return new(HttpStatusCode.NotFound);
        var id = asked.Segments[2].TrimEnd('/');
        return new(HttpStatusCode.OK)
        {
            Content = new StringContent("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" + (Profiles.TryGetValue(ulong.Parse(id), out var url)
                ? $"<profile><steamID64>{id}</steamID64><steamID><![CDATA[Somebody]]></steamID><avatarFull><![CDATA[{url}]]></avatarFull></profile>"
                : "<response><error><![CDATA[The specified profile could not be found.]]></error></response>")),
        };
    }

    /// <summary>What the browser brings back after the player signed in on Steam's page.</summary>
    public static Dictionary<string, string?> SignIn(string signInUrl, ulong player)
    {
        var asked = QueryHelpers.ParseQuery(new Uri(signInUrl).Query);
        var id = $"https://steamcommunity.com/openid/id/{player}";
        var answer = new Dictionary<string, string?>
        {
            ["openid.ns"] = "http://specs.openid.net/auth/2.0",
            ["openid.mode"] = "id_res",
            ["openid.op_endpoint"] = "https://steamcommunity.com/openid/login",
            ["openid.claimed_id"] = id,
            ["openid.identity"] = id,
            ["openid.return_to"] = asked["openid.return_to"],
            ["openid.response_nonce"] = Guid.NewGuid().ToString(),
            ["openid.assoc_handle"] = "1234567890",
            ["openid.signed"] = "signed,op_endpoint,claimed_id,identity,return_to,response_nonce,assoc_handle",
        };
        answer["openid.sig"] = Sign(answer);
        return answer;
    }

    static string Sign(IReadOnlyDictionary<string, string?> answer) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(
        "only Steam knows this" + string.Join('\n', answer["openid.signed"]!.Split(',').Select(k => answer.GetValueOrDefault("openid." + k))))));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        if (request.Method == HttpMethod.Get) return await AnswerPicture(request.RequestUri!);
        Assert.Equal("https://steamcommunity.com/openid/login", request.RequestUri!.ToString());
        var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(stop)).ToDictionary(p => p.Key, p => (string?)p.Value);
        Assert.Equal("check_authentication", form["openid.mode"]);
        lock (confirmed)
        {
            Checks++;
            var valid = form["openid.sig"] == Sign(form) && confirmed.Add(form["openid.sig"]!);
            return new(HttpStatusCode.OK) { Content = new StringContent($"ns:http://specs.openid.net/auth/2.0\nis_valid:{(valid ? "true" : "false")}\n") };
        }
    }
}

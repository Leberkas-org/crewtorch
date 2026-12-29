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

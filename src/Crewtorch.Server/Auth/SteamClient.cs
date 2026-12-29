using System.Text.Json;
using System.Text.RegularExpressions;
using Crewtorch.Core;
using Microsoft.AspNetCore.WebUtilities;

namespace Crewtorch.Server.Auth;

/// <summary>Sign-in through Steam's OpenID 2.0 page.</summary>
sealed partial class SteamClient(HttpClient http, ServerSettings settings, ILogger<SteamClient> log)
{
    const string Endpoint = "https://steamcommunity.com/openid/login";
    const string Namespace = "http://specs.openid.net/auth/2.0";
    static readonly string[] MustBeSigned = ["op_endpoint", "claimed_id", "identity", "return_to", "response_nonce", "assoc_handle"];

    public string SignInUrl(string state) => QueryHelpers.AddQueryString(Endpoint, new Dictionary<string, string?>
    {
        ["openid.ns"] = Namespace,
        ["openid.mode"] = "checkid_setup",
        ["openid.return_to"] = ReturnTo(state),
        ["openid.realm"] = settings.PublicUrl,
        ["openid.identity"] = Namespace + "/identifier_select",
        ["openid.claimed_id"] = Namespace + "/identifier_select",
    });

    /// <returns>The player, or null when Steam does not confirm the answer or it was not meant for this sign-in.</returns>
    public async Task<SteamId?> Verify(IQueryCollection query, string state, CancellationToken stop)
    {
        var answer = query.Where(p => p.Key.StartsWith("openid.", StringComparison.Ordinal)).ToDictionary(p => p.Key, p => p.Value);
        if (answer.Values.Any(v => v.Count != 1)) return null;
        string Get(string key) => answer.GetValueOrDefault("openid." + key).ToString();

        var signed = Get("signed").Split(',');
        var id = PlayerUrl().Match(Get("claimed_id"));
        if (Get("ns") != Namespace || Get("mode") != "id_res" || Get("op_endpoint") != Endpoint || Get("return_to") != ReturnTo(state)
            || !id.Success || Get("identity") != Get("claimed_id") || !MustBeSigned.All(signed.Contains))
            return null;

        var check = answer.ToDictionary(p => p.Key, p => p.Value.ToString());
        check["openid.mode"] = "check_authentication";
        using var response = await http.PostAsync(Endpoint, new FormUrlEncodedContent(check), stop);
        if (!response.IsSuccessStatusCode) return null;
        var confirmed = (await response.Content.ReadAsStringAsync(stop)).Split('\n').Contains("is_valid:true");
        return confirmed ? Wire.TrySteamId(id.Groups[1].Value) : null;
    }

    /// <returns>The name on Steam, or null without a Web API key or when Steam does not answer.</returns>
    public async Task<string?> FindName(SteamId player, CancellationToken stop)
    {
        if (settings.SteamApiKey is null) return null;
        try
        {
            using var json = JsonDocument.Parse(await http.GetStringAsync(
                "https://api.steampowered.com/ISteamUser/GetPlayerSummaries/v2/?key="
                + Uri.EscapeDataString(settings.SteamApiKey) + "&steamids=" + player.Text(), stop));
            var name = json.RootElement.GetProperty("response").GetProperty("players")[0].GetProperty("personaname").GetString();
            return string.IsNullOrWhiteSpace(name) ? null : new string([.. name.Where(c => !char.IsControl(c)).Take(60)]);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or IndexOutOfRangeException or InvalidOperationException
            || (e is TaskCanceledException && !stop.IsCancellationRequested))
        {
            log.LogWarning("Steam did not tell the name of a player ({Error}).", e.GetType().Name);
            return null;
        }
    }

    string ReturnTo(string state) => $"{settings.PublicUrl}/v1/auth/callback?state={state}";

    [GeneratedRegex(@"\Ahttps://steamcommunity\.com/openid/id/([0-9]{17})\z")]
    private static partial Regex PlayerUrl();
}

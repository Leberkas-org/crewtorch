using System.Collections.Immutable;
using System.Net;
using Crewtorch.Core;

namespace Crewtorch.Server;

sealed class InvalidSettingException(string name, string problem) : Exception($"{name} {problem}");

/// <summary>The details for the Impressum or the additions to the privacy policy, or the address of an own page instead.</summary>
sealed record OwnerPage(Uri? Address, string? Text);

sealed record ServerSettings(
    string PublicUrl,
    string MongoDb,
    string Database,
    ImmutableHashSet<SteamId> ServerAdmins,
    bool AnyoneCanCreateGroups,
    RetentionSettings Retention,
    long MaxVersionBytes,
    long GroupLimitBytes,
    Version MinimumAppVersion,
    string? SteamApiKey,
    ImmutableList<IPNetwork> TrustedProxies,
    OwnerPage? Imprint,
    OwnerPage? Privacy)
{
    /// <summary>Room for finishing what is going on when a group reaches its limit.</summary>
    public long GroupHardLimitBytes => GroupLimitBytes + 4 * MaxVersionBytes;

    public bool CanCreateGroups(SteamId player) => AnyoneCanCreateGroups || ServerAdmins.Contains(player);

    public static ServerSettings Read(IConfiguration config)
    {
        string? Get(string name) => config["CREWTORCH_" + name] is { } value && value.Trim() is { Length: > 0 } text ? text : null;
        string Required(string name) => Get(name) ?? throw new InvalidSettingException("CREWTORCH_" + name, "is required.");
        T Parse<T>(string name, T missing, Func<string, T?> parse) where T : class =>
            Get(name) is not { } text ? missing : parse(text) ?? throw new InvalidSettingException("CREWTORCH_" + name, "is not valid.");
        long Number(string name, long missing, long smallest, long largest) => Get(name) is not { } text ? missing
            : long.TryParse(text, out var number) && number >= smallest && number <= largest ? number
            : throw new InvalidSettingException("CREWTORCH_" + name, $"must be a number from {smallest} to {largest}.");

        OwnerPage? Owner(string name)
        {
            if (Get(name) is not { } text) return null;
            // Not every tool for containers can pass real line breaks.
            if (!text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return new(null, text.Replace("\\n", "\n").ReplaceLineEndings("\n"));
            return !text.Any(char.IsWhiteSpace) && Uri.TryCreate(text, UriKind.Absolute, out var address) ? new(address, null)
                : throw new InvalidSettingException("CREWTORCH_" + name, "is not a valid web address.");
        }

        var publicUrl = Parse("PUBLIC_URL", "", text =>
            Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme is "https" or "http" && url is { Query: "", Fragment: "" }
                ? text.TrimEnd('/')
                : null);
        if (publicUrl.Length == 0) Required("PUBLIC_URL");
        var anyone = Parse("ANYONE_CAN_CREATE_GROUPS", "false", text => bool.TryParse(text, out _) ? text : null);
        var admins = Parse("SERVER_ADMINS", [], text =>
        {
            var ids = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(Wire.TrySteamId).ToList();
            return ids.Contains(null) ? null : ids.Select(id => id!.Value).ToImmutableHashSet();
        });
        if (admins.IsEmpty && !bool.Parse(anyone))
            throw new InvalidSettingException("CREWTORCH_SERVER_ADMINS", "is required, unless CREWTORCH_ANYONE_CAN_CREATE_GROUPS is true.");

        return new(
            publicUrl,
            Required("MONGODB"),
            Get("DATABASE") ?? "crewtorch",
            admins,
            bool.Parse(anyone),
            new((int)Number("KEEP_RUNS", 10, 1, 1000), (int)Number("KEEP_SIDE_COPY_DAYS", 30, 1, 3650)),
            Number("MAX_VERSION_MB", 1024, 1, 16 * 1024) << 20,
            Number("GROUP_LIMIT_MB", 20 * 1024, 1, 1L << 30) << 20,
            Parse("MINIMUM_APP_VERSION", new Version(0, 0), text => Version.TryParse(text, out var version) ? version : null),
            Get("STEAM_API_KEY"),
            Parse("TRUSTED_PROXIES", [], text =>
            {
                var networks = ImmutableList<IPNetwork>.Empty;
                foreach (var part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!IPNetwork.TryParse(part, out var network)) return null;
                    networks = networks.Add(network);
                }
                return networks;
            }),
            Owner("IMPRINT"),
            Owner("PRIVACY"));
    }
}

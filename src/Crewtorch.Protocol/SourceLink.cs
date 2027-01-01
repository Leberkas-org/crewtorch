using System.Reflection;

namespace Crewtorch.Protocol;

/// <summary>The licence promises everybody who uses the app or the server the source code of exactly that version.</summary>
public static class SourceLink
{
    /// <returns>Null in a build that nobody has released.</returns>
    public static Uri? Of(Assembly assembly) =>
        Of(SettingOf(assembly), VersionOf(assembly));

    public static Uri? Of(string? address, string? version) =>
        address is { Length: > 0 } && version is not null ? new($"{address.TrimEnd('/')}/tree/v{version}") : null;

    /// <summary>The address of the project itself. Null in a build that nobody has released.</summary>
    public static Uri? AddressOf(string? address) => address is { Length: > 0 } ? new(address.TrimEnd('/')) : null;

    public static bool IsOnGitHub(Uri? address) => address?.Host == "github.com";

    public static string? SettingOf(Assembly assembly) =>
        assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "SourceAddress")?.Value;

    /// <summary>With the part after the hyphen that marks a pre-release.</summary>
    public static string? VersionOf(Assembly assembly) =>
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];
}

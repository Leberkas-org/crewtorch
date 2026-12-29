using System.Reflection;

namespace Crewtorch.Protocol;

/// <summary>The licence promises everybody who uses the app or the server the source code of exactly that version.</summary>
public static class SourceLink
{
    /// <returns>Null in a build that nobody has released.</returns>
    public static Uri? Of(Assembly assembly) =>
        Of(assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "SourceAddress")?.Value, VersionOf(assembly));

    public static Uri? Of(string? address, string? version) =>
        address is { Length: > 0 } && version is not null ? new($"{address.TrimEnd('/')}/tree/v{version}") : null;

    /// <summary>With the part after the hyphen that marks a pre-release.</summary>
    public static string? VersionOf(Assembly assembly) =>
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];
}

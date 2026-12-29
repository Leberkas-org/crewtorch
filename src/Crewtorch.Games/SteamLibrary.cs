using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Crewtorch.Games;

/// <summary>Finds the installed build of a game in Steam's own files.</summary>
public static partial class SteamLibrary
{
    public static string? SteamFolder() =>
        OperatingSystem.IsWindows() ? Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string : null;

    /// <returns>Null when Steam or the game is not found.</returns>
    public static string? InstalledBuild(uint appId, string? steamFolder)
    {
        if (steamFolder is null) return null;
        var libraries = Values(Path.Combine(steamFolder, "steamapps", "libraryfolders.vdf"), "path").Select(p => p.Replace(@"\\", @"\"));
        foreach (var library in libraries.Prepend(steamFolder))
        {
            var manifest = Path.Combine(library, "steamapps", $"appmanifest_{appId.ToString(CultureInfo.InvariantCulture)}.acf");
            if (Values(manifest, "buildid").FirstOrDefault() is { } build) return build;
        }
        return null;
    }

    /// <summary>The small icon Steam shows in its list. Its name is a hash, the other pictures have speaking names.</summary>
    /// <returns>Null when Steam has none.</returns>
    public static string? IconFile(uint appId, string? steamFolder)
    {
        if (steamFolder is null) return null;
        try
        {
            return Directory.EnumerateFiles(Path.Combine(steamFolder, "appcache", "librarycache", appId.ToString(CultureInfo.InvariantCulture)), "*.jpg")
                .FirstOrDefault(f => IconName().IsMatch(Path.GetFileName(f)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>False when one of the builds is unknown, because then there is nothing to warn about.</summary>
    public static bool IsOlder(string? installed, string? saved) =>
        long.TryParse(installed, NumberStyles.None, CultureInfo.InvariantCulture, out var mine)
        && long.TryParse(saved, NumberStyles.None, CultureInfo.InvariantCulture, out var theirs) && mine < theirs;

    static List<string> Values(string file, string key)
    {
        try
        {
            return [.. Pair().Matches(File.ReadAllText(file)).Where(m => m.Groups["key"].Value == key).Select(m => m.Groups["value"].Value)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    [GeneratedRegex(@"\A[0-9a-f]{40}\.jpg\z")]
    private static partial Regex IconName();

    [GeneratedRegex("\"(?<key>[^\"]+)\"[ \\t]+\"(?<value>[^\"]*)\"")]
    private static partial Regex Pair();
}

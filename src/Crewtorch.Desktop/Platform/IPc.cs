using Crewtorch.Client;
using Crewtorch.Core;
using Crewtorch.Protocol;

namespace Crewtorch.Desktop.Platform;

/// <summary>What the app needs from Windows. Tests use their own.</summary>
public interface IPc
{
    string Name { get; }

    /// <summary>Opens a page in the browser, or a steam:// address in Steam.</summary>
    void Open(Uri page);
    bool StartsWithWindows { get; set; }
    bool IsInstalled(uint steamAppId);

    /// <returns>Null when Steam has no icon for the game.</returns>
    string? IconFile(uint steamAppId);

    (Uri Server, SteamId Player, string Token)? SignedIn(ClientFolder folder);
    void Remember(ClientFolder folder, Uri server, SignedIn signedIn);
}

/// <summary>Finds, downloads and installs new versions of the app.</summary>
public interface IUpdates
{
    /// <summary>Downloads a newer version if there is one.</summary>
    /// <returns>The version that is ready, or null when the app is up to date.</returns>
    /// <exception cref="Exception">The search did not work.</exception>
    Task<string?> Find(CancellationToken stop);

    /// <summary>Installs the downloaded version as soon as this process has ended, and starts it.</summary>
    void InstallAfterExit();
}

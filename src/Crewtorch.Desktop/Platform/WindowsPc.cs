using System.Diagnostics;
using System.Runtime.Versioning;
using Crewtorch.Client;
using Crewtorch.Core;
using Crewtorch.Games;
using Crewtorch.Protocol;
using Microsoft.Win32;

namespace Crewtorch.Desktop.Platform;

[SupportedOSPlatform("windows")]
sealed class WindowsPc : IPc
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", ValueName = "Crewtorch";
    public const string InTray = "--tray";

    public string Name => Environment.MachineName;

    public void Open(Uri page)
    {
        // Links can come from a server, and Windows would start a program for other kinds of addresses.
        if (page.Scheme is not ("https" or "http" or "steam")) throw new ArgumentException("Only web pages and Steam can be opened.", nameof(page));
        Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true })?.Dispose();
    }

    public bool StartsWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is not null;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(ValueName, $"\"{Environment.ProcessPath}\" {InTray}");
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    public bool IsInstalled(uint steamAppId) => SteamLibrary.InstalledBuild(steamAppId, SteamLibrary.SteamFolder()) is not null;
    public string? IconFile(uint steamAppId) => SteamLibrary.IconFile(steamAppId, SteamLibrary.SteamFolder());
    public (Uri Server, SteamId Player, string Token)? SignedIn(ClientFolder folder) => folder.SignedIn();
    public void Remember(ClientFolder folder, Uri server, SignedIn signedIn) => folder.Remember(server, signedIn);
}

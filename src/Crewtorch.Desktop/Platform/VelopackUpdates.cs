using System.Reflection;
using Velopack;
using Velopack.Sources;

namespace Crewtorch.Desktop.Platform;

/// <summary>What the release build wrote into the app.</summary>
public static class Build
{
    public static string Version { get; } = typeof(Build).Assembly.GetName().Version!.ToString(3);
    public static string? FullVersion { get; } = typeof(Build).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];
    public static string? UpdateFeed => Value("UpdateFeed");

    /// <summary>The source code of exactly this version, or null in a build nobody has released.</summary>
    public static Uri? Source => SourceOf(Value("SourceAddress"), FullVersion);

    internal static Uri? SourceOf(string? address, string? version) =>
        address is { Length: > 0 } && version is not null ? new($"{address.TrimEnd('/')}/tree/v{version}") : null;

    static string? Value(string key) =>
        typeof(Build).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value is { Length: > 0 } value ? value : null;
}

sealed class VelopackUpdates : IUpdates
{
    readonly UpdateManager? manager;

    public VelopackUpdates(string? feed)
    {
        if (feed is null) return;
        // A pre-release only updates to other pre-releases if it is one itself.
        IUpdateSource source = Uri.TryCreate(feed, UriKind.Absolute, out var address) && address.Scheme == "https"
            ? new GithubSource(feed, null, Build.FullVersion?.Contains('-') == true) : new SimpleFileSource(new DirectoryInfo(feed));
        manager = new(source);
    }

    public bool IsReady => manager is { IsInstalled: true, UpdatePendingRestart: not null };

    public async Task<string?> Find(CancellationToken stop)
    {
        if (manager is not { IsInstalled: true }) return null;
        if (await manager.CheckForUpdatesAsync() is { } update) await manager.DownloadUpdatesAsync(update, cancelToken: stop);
        return manager.UpdatePendingRestart?.Version.ToString();
    }

    public void InstallAfterExit()
    {
        if (manager?.UpdatePendingRestart is { } update) manager.WaitExitThenApplyUpdates(update, silent: false, restart: true);
    }
}

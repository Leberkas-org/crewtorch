using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Crewtorch.Games;

namespace Crewtorch.Client.Worlds;

public interface IGameWatch
{
    /// <returns>Something that is different for every start of the game, or null while it is closed.</returns>
    string? Running { get; }
    string? InstalledBuild { get; }
    LiveDetails Live { get; }
}

/// <summary>Watches the real game on this PC.</summary>
public sealed class GameWatch(Game game, TimeProvider clock) : IGameWatch
{
    readonly Lock gate = new();
    IGameLog log = game.Rules.CreateLog();
    string? logOf;
    long position;
    string half = "";
    string? build;
    DateTimeOffset buildReadAt;

    public string? Running
    {
        get
        {
            var processes = Process.GetProcessesByName(game.ProcessName);
            try
            {
                return processes.Length == 0 ? null : Name(processes[0]);
            }
            finally
            {
                foreach (var process in processes) process.Dispose();
            }
        }
    }

    public string? InstalledBuild
    {
        get
        {
            lock (gate)
            {
                if (clock.GetUtcNow() - buildReadAt > TimeSpan.FromSeconds(10))
                    (build, buildReadAt) = (SteamLibrary.InstalledBuild(game.SteamAppId, SteamLibrary.SteamFolder()), clock.GetUtcNow());
                return build;
            }
        }
    }

    /// <summary>Reads what the game has logged since the last look. Any problem only means fewer details.</summary>
    public LiveDetails Live
    {
        get
        {
            lock (gate)
            {
                var running = Running;
                if (running is null || game.LogFile is not { } path) return LiveDetails.None;
                try
                {
                    if (running != logOf) (log, logOf, position, half) = (game.Rules.CreateLog(), running, 0, "");
                    using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    if (file.Length < position) (log, position, half) = (game.Rules.CreateLog(), 0, "");
                    file.Position = position;
                    using var reader = new StreamReader(file, Encoding.UTF8);
                    var lines = (half + reader.ReadToEnd()).Split('\n');
                    position = file.Position;
                    half = lines[^1];
                    foreach (var line in lines[..^1]) log.Read(line.TrimEnd('\r'), File.GetLastWriteTimeUtc(path));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    return log.Details;
                }
                return log.Details;
            }
        }
    }

    static string Name(Process process)
    {
        try
        {
            return $"{process.Id.ToString(CultureInfo.InvariantCulture)}@{process.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture)}";
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return process.Id.ToString(CultureInfo.InvariantCulture);
        }
    }
}

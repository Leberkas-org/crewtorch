using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Crewtorch.Core;
using Crewtorch.Games.DirtTown;

namespace Crewtorch.Games;

/// <summary>What the header of a save says about it.</summary>
/// <param name="Kind">Saves of different kinds never belong to the same world. In Dirt Town this is the site.</param>
/// <param name="Title">The name the game shows for this kind.</param>
/// <param name="Mark">Stays the same for all saves of a world.</param>
/// <param name="Progress">Grows while a world is played.</param>
/// <param name="EndIsKnown">The end of the file was recognised, so the save is complete. False only for formats this app does not know.</param>
public sealed record SaveInfo(string Kind, string Title, string Mark, long Progress, bool EndIsKnown = true);

public sealed record FoundSave(string Path, SaveInfo Info, long Size, DateTimeOffset SavedAt)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>What differs between games beyond names and folders. All games so far keep a world in one file.</summary>
public interface IGameRules
{
    /// <returns>Null when this is not a save of the game.</returns>
    SaveInfo? Read(Stream save);

    /// <summary>The name a world has on the server, whatever slot it is in.</summary>
    string SharedFileName(SaveInfo info);

    bool IsSaveFileName(string fileName);

    /// <returns>The name the game itself would use for the next save of this kind.</returns>
    string FreeSlot(SaveInfo info, IReadOnlyCollection<string> existingFileNames);

    bool IsSameWorld(SaveInfo known, SaveInfo now);

    /// <summary>Tells the player which entry to load.</summary>
    Sentence HowToLoad(string fileName, SaveInfo info, DateTimeOffset savedAt);

    /// <summary>How long the world was played, from <see cref="SaveInfo.Progress"/>.</summary>
    TimeSpan Played(long progress);

    IGameLog CreateLog();
}

/// <param name="Players">Including the host.</param>
public sealed record LiveDetails(bool IsHosting, int? Players, DateTimeOffset? LastSaveAt)
{
    public static readonly LiveDetails None = new(false, null, null);
}

/// <summary>Reads the lines a game logs. It only improves what friends see, so unknown lines are ignored.</summary>
public interface IGameLog
{
    LiveDetails Details { get; }

    /// <returns>True when the line says that a save was just finished.</returns>
    bool Read(string line, DateTimeOffset now);
}

sealed record GameEntry(string Id, string Name, uint SteamAppId, string ProcessName, string SaveFolder, string? LogFile, string Rules);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ImmutableList<GameEntry>))]
sealed partial class GamesJson : JsonSerializerContext;

public sealed class Game
{
    readonly GameEntry entry;
    readonly Func<string, string> expand;

    internal Game(GameEntry entry, IGameRules rules, Func<string, string>? expand = null)
    {
        (this.entry, Rules) = (entry, rules);
        this.expand = expand ?? Environment.ExpandEnvironmentVariables;
    }

    public static ImmutableList<Game> All { get; } = Load(typeof(Game).Assembly.GetManifestResourceStream("games.json")!);

    public static Game? Find(string id) => All.Find(g => g.Id == id);

    public string Id => entry.Id;
    public string Name => entry.Name;
    public uint SteamAppId => entry.SteamAppId;
    public string ProcessName => entry.ProcessName;
    public IGameRules Rules { get; }

    public string? LogFile => entry.LogFile is { } file ? Path.GetFullPath(expand(file)) : null;

    public string SaveFolder(SteamId player) => Path.GetFullPath(expand(entry.SaveFolder.Replace(
        "{steamAccountId}", (player.Value - SteamId.FirstIndividual).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)));

    /// <summary>The same game with its folders below another one, for tests.</summary>
    public Game In(string appData) =>
        new(entry, Rules, path => path.Replace("%APPDATA%", appData, StringComparison.Ordinal));

    /// <returns>Null when the save folder does not exist.</returns>
    public ImmutableList<FoundSave>? FindSaves(SteamId player)
    {
        var folder = new DirectoryInfo(SaveFolder(player));
        if (!folder.Exists) return null;
        var saves = ImmutableList.CreateBuilder<FoundSave>();
        foreach (var file in folder.EnumerateFiles().Where(f => Rules.IsSaveFileName(f.Name)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            if (Read(file.FullName) is { } info) saves.Add(new(file.FullName, info, file.Length, file.LastWriteTimeUtc));
        return saves.ToImmutable();
    }

    /// <returns>Null when the file is gone, cannot be read, or is not a save of this game.</returns>
    public SaveInfo? Read(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Rules.Read(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Reads definitions in the format of <c>games.json</c>.</summary>
    public static ImmutableList<Game> Load(Stream json)
    {
        using var _ = json;
        return [.. JsonSerializer.Deserialize(json, GamesJson.Default.ImmutableListGameEntry)!.Select(e => new Game(e, e.Rules switch
        {
            "dirt-town" => new DirtTownRules(),
            _ => throw new InvalidOperationException($"Unknown rules \"{e.Rules}\"."),
        }))];
    }
}

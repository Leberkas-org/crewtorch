using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Crewtorch.Core;

namespace Crewtorch.Games.ScheduleOne;

/// <summary>
/// A save is a folder SaveGame_1 to SaveGame_5 with hundreds of JSON files. Game.json has the name of the organisation
/// and the seed, Time.json the playtime in seconds. The host is Players/Player_0, and a guest is Players/Player_ with
/// the SteamID64. The file Player.json in it names the player.
/// </summary>
public sealed partial class ScheduleOneRules : IGameRules, IFolderRules
{
    const int Slots = 5, LongestTitle = 100;

    public IFolderRules Folder => this;
    public TimeSpan Settled => TimeSpan.FromSeconds(5);

    // Real saves have up to 800 files and 4 MB.
    public int MostFiles => 20_000;
    public long MostBytes => 200L * 1024 * 1024;
    public string HostFolder => "Players/Player_0";

    public string FolderOf(SteamId player) => "Players/Player_" + player.Value.ToString(CultureInfo.InvariantCulture);

    public string? FolderOfHost(Func<string, byte[]?> read) =>
        read(HostFolder + "/Player.json") is { } content && Text(content, "PlayerCode") is { } code
        && ulong.TryParse(code, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > SteamId.FirstIndividual ? FolderOf(new(id)) : null;

    /// <summary>Every file must be complete, because the game does not write them all at once.</summary>
    public SaveInfo? Read(Stream save)
    {
        string? title = null;
        long? seed = null;
        double? played = null;
        var isComplete = true;
        try
        {
            FolderPackage.ReadFiles(save, (name, stream) =>
            {
                if (!isComplete || !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return;
                var content = new byte[stream.Length];
                stream.ReadExactly(content);
                if (!IsJson(content)) isComplete = false;
                else if (name == "Game.json") (title, seed) = (Text(content, "OrganisationName"), (long?)Number(content, "Seed"));
                else if (name == "Time.json") played = Number(content, "Playtime");
            });
        }
        catch (Exception e) when (e is BadPackageException or EndOfStreamException)
        {
            return null;
        }
        if (!isComplete || seed is not { } mark || played is not (>= 0 and < int.MaxValue)) return null;
        title = string.IsNullOrWhiteSpace(title) ? "Schedule I" : title.Trim();
        return new("save", title[..Math.Min(title.Length, LongestTitle)], mark.ToString(CultureInfo.InvariantCulture), (long)played);
    }

    public string SharedFileName(SaveInfo info) => "SaveGame.tar";
    public bool IsSharedFileName(string fileName) => fileName == "SaveGame.tar";
    public bool IsSaveFileName(string fileName) => SlotName().IsMatch(fileName);

    public string? FreeSlot(SaveInfo info, IReadOnlyCollection<string> existingFileNames) =>
        Enumerable.Range(1, Slots).Select(i => "SaveGame_" + i.ToString(CultureInfo.InvariantCulture)).FirstOrDefault(n => !existingFileNames.Contains(n, StringComparer.OrdinalIgnoreCase));

    public bool IsSameWorld(SaveInfo known, SaveInfo now) => now.Mark == known.Mark && now.Progress >= known.Progress;

    public Sentence HowToLoad(string fileName, SaveInfo info, DateTimeOffset savedAt) => new(ScheduleOneSentences.LoadSlot, info.Title, SlotName().Match(fileName).Groups[1].Value);

    public TimeSpan Played(long progress) => TimeSpan.FromSeconds(Math.Clamp(progress, 0, int.MaxValue));

    public IGameLog CreateLog() => new SilentLog();

    static bool IsJson(byte[] content)
    {
        try
        {
            var reader = new Utf8JsonReader(WithoutMark(content));
            var hasContent = false;
            while (reader.Read()) hasContent = true;
            return hasContent;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    static ReadOnlySpan<byte> WithoutMark(ReadOnlySpan<byte> content) => content.StartsWith("\uFEFF"u8) ? content[3..] : content;

    static string? Text(byte[] content, string name) => Value(content, name) is { ValueKind: JsonValueKind.String } value ? Text(value) : null;

    static string? Text(JsonElement value)
    {
        try { return value.GetString(); }
        catch (InvalidOperationException) { return null; } // It has half a character.
    }

    static double? Number(byte[] content, string name) => Value(content, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out var number) ? number : null;

    static JsonElement? Value(byte[] content, string name)
    {
        try
        {
            var reader = new Utf8JsonReader(WithoutMark(content));
            return JsonElement.ParseValue(ref reader) is { ValueKind: JsonValueKind.Object } all && all.TryGetProperty(name, out var value) ? value : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"\ASaveGame_([1-5])\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SlotName();

    /// <summary>Its log does not say who has joined.</summary>
    sealed class SilentLog : IGameLog
    {
        public LiveDetails Details => LiveDetails.None;
        public bool Read(string line, DateTimeOffset now) => false;
    }
}

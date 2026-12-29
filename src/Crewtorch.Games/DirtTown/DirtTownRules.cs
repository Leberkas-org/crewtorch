using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Crewtorch.Core;

namespace Crewtorch.Games.DirtTown;

/// <summary>
/// A save starts with DIGSAVEG, the format version (u32), the ground stamp (8 bytes), the path of the site as a u32
/// length and text, and the tick (u32). The numbers are little endian. It ends with the kinds of machines: their number
/// (u32) and for each a length (one byte) and a name.
/// </summary>
public sealed partial class DirtTownRules : IGameRules
{
    const int LongestSitePath = 512, LongestEnd = 8 * 1024;

    // The game writes it into its log.
    const double TicksPerSecond = 60;

    // Other versions could end differently. For them it is only reported, so that a game update does not stop everything.
    const uint VersionWithKnownEnd = 41;
    static readonly SearchValues<byte> NameLetters = SearchValues.Create("abcdefghijklmnopqrstuvwxyz0123456789_"u8);

    public SaveInfo? Read(Stream save)
    {
        Span<byte> start = stackalloc byte[24];
        if (save.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) < start.Length || !start.StartsWith("DIGSAVEG"u8)) return null;
        var length = BinaryPrimitives.ReadUInt32LittleEndian(start[20..]);
        if (length is 0 or > LongestSitePath) return null;

        Span<byte> rest = stackalloc byte[(int)length + 5];
        // One byte more than the tick, because nothing after the header means that the file was cut off.
        if (save.ReadAtLeast(rest, rest.Length, throwOnEndOfStream: false) < rest.Length) return null;
        var path = Encoding.UTF8.GetString(rest[..(int)length]);
        if (SitePath().Match(path) is not { Success: true } site) return null;
        var tick = BinaryPrimitives.ReadUInt32LittleEndian(rest[(int)length..]);
        var hasEnd = HasEnd(save);
        if (!hasEnd && BinaryPrimitives.ReadUInt32LittleEndian(start[8..]) == VersionWithKnownEnd) return null;
        var name = site.Groups["name"].Value;
        return new(name, Title(name), Convert.ToHexStringLower(start[12..20]), tick, hasEnd);
    }

    /// <summary>False when the game was stopped in the middle of saving. The start of such a file looks fine.</summary>
    static bool HasEnd(Stream save)
    {
        var end = new byte[(int)Math.Min(LongestEnd, save.Length)];
        save.Position = save.Length - end.Length;
        save.ReadExactly(end);
        for (var at = end.Length - 5; at >= 0; at--)
        {
            var count = BinaryPrimitives.ReadUInt32LittleEndian(end.AsSpan(at));
            if (count is 0 or > 1000) continue;
            var next = at + 4;
            while (count > 0 && next < end.Length && end[next] > 1 && next + end[next] < end.Length
                && !end.AsSpan(next + 1, end[next]).ContainsAnyExcept(NameLetters))
            {
                next += 1 + end[next];
                count--;
            }
            if (count == 0 && next == end.Length) return true;
        }
        return false;
    }

    public string SharedFileName(SaveInfo info) => info.Kind + ".save";

    public bool IsSaveFileName(string fileName) => SlotName().IsMatch(fileName);

    public string FreeSlot(SaveInfo info, IReadOnlyCollection<string> existingFileNames)
    {
        for (var slot = 1; ; slot++)
        {
            var name = slot == 1 ? $"{info.Kind}.save" : $"{info.Kind}.{slot.ToString(CultureInfo.InvariantCulture)}.save";
            if (!existingFileNames.Contains(name, StringComparer.OrdinalIgnoreCase)) return name;
        }
    }

    public bool IsSameWorld(SaveInfo known, SaveInfo now) =>
        now.Kind == known.Kind && now.Mark == known.Mark && now.Progress >= known.Progress;

    public Sentence HowToLoad(string fileName, SaveInfo info, DateTimeOffset savedAt)
    {
        var slot = SlotName().Match(fileName).Groups["slot"].Value;
        return slot.Length == 0
            ? new(DirtTownSentences.LoadFirst, info.Title, savedAt.ToLocalTime(), fileName)
            : new(DirtTownSentences.LoadNumber, info.Title, slot, savedAt.ToLocalTime(), fileName);
    }

    public TimeSpan Played(long progress) => TimeSpan.FromSeconds(Math.Clamp(progress / TicksPerSecond, 0, int.MaxValue));

    public IGameLog CreateLog() => new DirtTownLog();

    static string Title(string site) =>
        string.Join(' ', site.Split('_', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));

    [GeneratedRegex(@"(?:\A|[/\\])(?<name>[a-z0-9][a-z0-9_\-]{0,99})\.toml\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SitePath();

    [GeneratedRegex(@"\A(?<name>[a-z0-9][a-z0-9_\-]{0,99})(?:\.(?<slot>[2-9]|[1-9][0-9]{1,3}))?\.save\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SlotName();
}

/// <summary>Knows the few lines about hosting, joining and saving.</summary>
public sealed partial class DirtTownLog : IGameLog
{
    readonly HashSet<string> guests = [];

    public LiveDetails Details { get; private set; } = LiveDetails.None;

    public bool Read(string line, DateTimeOffset now)
    {
        if (line.StartsWith("save: wrote ", StringComparison.Ordinal))
        {
            Details = Details with { LastSaveAt = now };
            return true;
        }
        if (line.StartsWith("net: hosting on ", StringComparison.Ordinal)) Show(hosting: true);
        else if (line.StartsWith("net: left the session", StringComparison.Ordinal) || line.StartsWith("exit: ", StringComparison.Ordinal)) Show(hosting: false);
        else if (Guest().Match(line) is { Success: true } guest)
        {
            if (guest.Groups["what"].Value == "joined") guests.Add(guest.Groups["id"].Value);
            else guests.Remove(guest.Groups["id"].Value);
            if (Details.IsHosting) Details = Details with { Players = guests.Count + 1 };
        }
        return false;
    }

    void Show(bool hosting)
    {
        guests.Clear();
        Details = Details with { IsHosting = hosting, Players = hosting ? 1 : null };
    }

    [GeneratedRegex(@"\Anet: player (?<id>[0-9]+) (?<what>joined|left|leaves)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Guest();
}

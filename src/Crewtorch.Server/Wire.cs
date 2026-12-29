using System.Collections.Immutable;
using System.Globalization;
using Crewtorch.Core;
using Crewtorch.Protocol;

namespace Crewtorch.Server;

/// <summary>Turns untrusted values from requests into the types of the core.</summary>
static class Wire
{
    public const int ChunkSize = 4 * 1024 * 1024;

    public static SteamId? TrySteamId(string? text) =>
        ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
        && id > Crewtorch.Core.SteamId.FirstIndividual && id <= Crewtorch.Core.SteamId.FirstIndividual + uint.MaxValue
            ? new SteamId(id)
            : null;

    public static SteamId SteamId(string text) => TrySteamId(text) ?? throw ProblemException.Invalid("Not a SteamID64.");
    public static string Text(this SteamId id) => id.Value.ToString(CultureInfo.InvariantCulture);

    public static Guid Id(Guid value) => value != Guid.Empty ? value : throw ProblemException.Invalid("An ID is empty.");
    public static RequestId Request(Guid value) => new(Id(value));
    public static SessionId Session(Guid value) => new(Id(value));
    public static VersionId Version(Guid value) => new(Id(value));

    public static string Name(string text, int longest = 60)
    {
        var name = text.Trim();
        return name.Length > 0 && name.Length <= longest && !name.Any(char.IsControl)
            ? name
            : throw ProblemException.Invalid($"A name needs 1 to {longest} characters.");
    }

    public static bool IsHash(string? text) =>
        text is { Length: 64 } && text.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    public static NewVersion NewVersion(VersionUpload upload, long maxBytes, bool isFirst = false)
    {
        if (upload.Files.Count is 0 or > 1000) throw ProblemException.Invalid("A version needs 1 to 1000 files.");
        if (upload.GameBuild.Length > 100) throw ProblemException.Invalid("The game build is too long.");
        foreach (var file in upload.Files)
        {
            if (!IsSafePath(file.Path)) throw ProblemException.Invalid("A file path is not allowed.");
            if (file.Size < 0 || !IsHash(file.Sha256) || !file.Chunks.All(IsHash)) throw ProblemException.Invalid("A file entry is not valid.");
            if (file.Size > maxBytes) throw TooLarge();
            if (file.Chunks.Count != (file.Size + ChunkSize - 1) / ChunkSize)
                throw ProblemException.Invalid("The number of chunks does not fit the file size.");
        }
        if (upload.Files.DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase).Count() != upload.Files.Count)
            throw ProblemException.Invalid("A file path is used twice.");
        if (upload.Files.Sum(f => f.Size) > maxBytes) throw TooLarge();

        var id = Version(upload.Id);
        return new(id, isFirst ? id : Version(upload.BasedOn ?? Guid.Empty), new RunId(Id(upload.RunId)), upload.GameBuild,
            [.. upload.Files.Select(f => new SaveFile(f.Path, f.Size, f.Sha256, f.Chunks))], upload.Progress);
    }

    static ProblemException TooLarge() => new(413, Codes.VersionTooLarge, "This save is larger than the server allows.");

    static bool IsSafePath(string path) =>
        path.Length is > 0 and <= 260
        && !path.Any(c => char.IsControl(c) || "\\:*?\"<>|".Contains(c))
        && path.Split('/').All(part => part.Trim(' ', '.').Length > 0 && part == part.TrimStart(' ').TrimEnd(' ', '.'));
}

using System.Formats.Tar;
using System.Text;
using Crewtorch.Core;

namespace Crewtorch.Games;

/// <summary>What differs between games that keep a world in a folder.</summary>
public interface IFolderRules
{
    /// <summary>Such a game writes many files one after another. After this time without a change it has finished.</summary>
    TimeSpan Settled { get; }
    int MostFiles { get; }
    long MostBytes { get; }

    /// <summary>Where the game keeps the character of the host. The characters of guests have folders with their own names.</summary>
    string HostFolder { get; }

    /// <summary>The folder the current host would have as a guest, or null when the save does not say who that is.</summary>
    string? FolderOfHost(Func<string, byte[]?> read);
    string FolderOf(SteamId player);
}

/// <summary>A package or a folder contains something that does not belong into a save.</summary>
public sealed class BadPackageException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Turns a save folder into one file and back. The same content always gives the same bytes, so a hash tells whether
/// anything has changed. A package does not know who hosts: in it, every character has the name of its player. Only
/// folder names are changed for that, never the content of a file. It is a normal tar file, so it can be opened without
/// this app if everything else fails.
/// </summary>
public static class FolderPackage
{
    static readonly EnumerationOptions Everything = new() { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false };
    static readonly HashSet<string> Devices = new(["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        .. Enumerable.Range(0, 10).SelectMany(i => new[] { "COM" + i, "LPT" + i })], StringComparer.OrdinalIgnoreCase);

    /// <summary>All files and folders below a save folder. Links are refused, because they lead out of it.</summary>
    public static IEnumerable<FileSystemInfo> Entries(string folder) => new DirectoryInfo(folder).EnumerateFileSystemInfos("*", Everything)
        .Select(e => (e.Attributes & FileAttributes.ReparsePoint) == 0 ? e : throw new BadPackageException($"{e.Name} is a link."));

    /// <param name="player">Who hosts on this PC. Only used when the save itself does not say it.</param>
    /// <exception cref="BadPackageException">The folder has something that cannot be part of a save.</exception>
    public static void Pack(string folder, IFolderRules rules, Stream to, SteamId? player = null)
    {
        byte[]? Read(string name)
        {
            var path = Path.Combine(folder, name);
            return File.Exists(path) ? Content(path) : null;
        }

        var (files, folders) = (new List<string>(), new List<string>());
        var size = 0L;
        foreach (var entry in Entries(folder))
        {
            var name = Path.GetRelativePath(folder, entry.FullName).Replace(Path.DirectorySeparatorChar, '/');
            if (!IsSafe(name)) throw new BadPackageException($"The name {name} is not allowed.");
            if (entry is FileInfo file)
            {
                files.Add(name);
                size += file.Length;
            }
            else if (!Directory.EnumerateFileSystemEntries(entry.FullName).Any()) folders.Add(name);
            if (files.Count + folders.Count > rules.MostFiles || size > rules.MostBytes) throw new BadPackageException("This is too much for a save.");
        }

        var host = rules.FolderOfHost(Read)
            ?? (player is { } me && files.Concat(folders).Any(f => IsIn(f, rules.HostFolder)) ? rules.FolderOf(me) : null);
        // Left from an earlier time as a guest. What the host plays is newer, and there can be only one of each.
        if (host is not null) files.RemoveAll(f => IsIn(f, host));
        if (host is not null) folders.RemoveAll(f => IsIn(f, host));
        string Shared(string name) => host is null ? name : Renamed(name, rules.HostFolder, host);

        using var tar = new TarWriter(to, TarEntryFormat.Ustar, leaveOpen: true);
        foreach (var (name, isFile) in files.Select(f => (f, true)).Concat(folders.Select(f => (f, false))).OrderBy(f => Shared(f.Item1), StringComparer.Ordinal))
        {
            var entry = Entry(isFile ? TarEntryType.RegularFile : TarEntryType.Directory, Shared(name));
            if (isFile) entry.DataStream = new MemoryStream(Content(Path.Combine(folder, name)));
            tar.WriteEntry(entry);
        }
    }

    static UstarTarEntry Entry(TarEntryType type, string name)
    {
        try
        {
            return new(type, name) { ModificationTime = DateTimeOffset.UnixEpoch, Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite };
        }
        catch (ArgumentException e)
        {
            throw new BadPackageException($"The name {name} is too long.", e);
        }
    }

    /// <summary>Checks everything first and then creates the folder with all files, as this player needs it for hosting.</summary>
    /// <exception cref="BadPackageException">Nothing was written.</exception>
    public static void Unpack(Stream package, string folder, IFolderRules rules, SteamId player)
    {
        string InGame(string name) => Renamed(name, rules.FolderOf(player), rules.HostFolder);
        var start = package.Position;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var size = 0L;
        Read(package, (name, isFile, length, _) =>
        {
            size += length;
            if (!names.Add(InGame(name))) throw new BadPackageException($"The name {name} is used twice.");
            if (names.Count > rules.MostFiles || size > rules.MostBytes) throw new BadPackageException("This is too much for a save.");
        });
        if (names.Count == 0) throw new BadPackageException("The package is empty.");

        package.Position = start;
        Directory.CreateDirectory(folder);
        Read(package, (name, isFile, _, content) =>
        {
            var path = Path.Combine(folder, InGame(name).Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(isFile ? Path.GetDirectoryName(path)! : path);
            if (!isFile) return;
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            content?.CopyTo(file);
            file.Flush(flushToDisk: true);
        });
    }

    /// <summary>Reads the files of a package one after another.</summary>
    /// <exception cref="BadPackageException">This is not a complete package.</exception>
    public static void ReadFiles(Stream package, Action<string, Stream> each) =>
        Read(package, (name, isFile, _, content) => { if (isFile) each(name, content ?? Stream.Null); });

    static void Read(Stream package, Action<string, bool, long, Stream?> each)
    {
        try
        {
            using var tar = new TarReader(package, leaveOpen: true);
            while (tar.GetNextEntry() is { } entry)
            {
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.Directory)) throw new BadPackageException($"{entry.Name} is not a file.");
                var name = entry.EntryType == TarEntryType.Directory ? entry.Name.TrimEnd('/') : entry.Name;
                if (!IsSafe(name)) throw new BadPackageException($"The name {name} is not allowed.");
                if (entry.DataStream is { } content && content.Length != entry.Length) throw new BadPackageException("The package is cut off.");
                each(name, entry.EntryType == TarEntryType.RegularFile, entry.Length, entry.DataStream);
            }
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or FormatException)
        {
            throw new BadPackageException("This is not a complete package.", e);
        }
    }

    static byte[] Content(string path)
    {
        // The game may write or replace the file at the same time. The caller notices the change afterwards.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var content = new byte[file.Length];
        file.ReadExactly(content);
        return content;
    }

    static bool IsIn(string name, string folder) =>
        name.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && (name.Length == folder.Length || name[folder.Length] == '/');

    static string Renamed(string name, string from, string to) => IsIn(name, from) ? to + name[from.Length..] : name;

    static bool IsSafe(string name) =>
        name.Length is > 0 and <= 200 && !name.Any(c => char.IsControl(c) || "\\:*?\"<>|".Contains(c))
        && name.Split('/').All(part => part.Length > 0 && part[^1] is not ('.' or ' ') && part[0] != ' ' && !Devices.Contains(part.Split('.')[0].TrimEnd()));
}

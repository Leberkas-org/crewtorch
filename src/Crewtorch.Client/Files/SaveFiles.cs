using System.Security.Cryptography;
using Crewtorch.Core;

namespace Crewtorch.Client.Files;

/// <param name="Files">Only for folders: a hash over the names, sizes and times of all files.</param>
public sealed record Stamp(long Size, DateTimeOffset ModifiedAt, string? Files = null)
{
    /// <returns>Null when the file does not exist.</returns>
    public static Stamp? Of(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? new(file.Length, file.LastWriteTimeUtc) : null;
    }
}

/// <summary>A file was not what the app had noted about it, so it was left alone.</summary>
public sealed class UnexpectedFileException(Sentence sentence) : Exception(sentence.ToString())
{
    public Sentence Sentence => sentence;
}

/// <param name="checkpoint">Called after every single step. Tests stop here to imitate a power cut.</param>
public sealed class SaveFiles(Action<string>? checkpoint = null)
{
    public const string TemporaryPrefix = "~crewtorch-";

    internal void Did(string step) => checkpoint?.Invoke(step);

    public static string Hash(string path)
    {
        using var file = OpenShared(path);
        return Convert.ToHexStringLower(SHA256.HashData(file));
    }

    /// <summary>
    /// The game can still write, rename or delete the file. Windows does not allow anybody to rename another file over
    /// it meanwhile, so it is opened only when nothing has changed for a while and closed after one quick read.
    /// </summary>
    public static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);

    public static bool Has(string path, string hash) => File.Exists(path) && Hash(path) == hash;

    static string TemporaryFor(string target, string hash) => Path.Combine(Path.GetDirectoryName(target)!, TemporaryPrefix + hash[..16] + ".tmp");

    /// <summary>Removes what <see cref="Place"/> left behind before the file became visible.</summary>
    public static void ForgetPlacing(string target, string hash) => TryForget(TemporaryFor(target, hash));

    /// <summary>
    /// Puts a checked file into a game folder under a name that must be free. The file appears there complete or not
    /// at all, and the source is removed only afterwards. Can be repeated after an interruption.
    /// </summary>
    public void Place(string source, string target, string hash)
    {
        RefuseLinks(target);
        var temporary = TemporaryFor(target, hash);
        if (File.Exists(target))
        {
            // Only possible when an earlier attempt got this far: the name was free when it was chosen.
            if (!Has(target, hash)) throw new UnexpectedFileException(new(Say.NameTaken, Path.GetFileName(target)));
        }
        else
        {
            CopyChecked(source, temporary, hash);
            Did("copied into the game folder");
            File.Move(temporary, target, overwrite: false);
            Did("visible in the game folder");
        }
        Forget(temporary);
        Forget(source);
        Did("source removed");
    }

    /// <summary>
    /// Moves a file out of a game folder into the library. The original is removed only when a checked copy exists and
    /// the original is still exactly that file. Can be repeated after an interruption.
    /// </summary>
    public void MoveOut(string source, string target, string hash)
    {
        RefuseLinks(source);
        if (File.Exists(source))
        {
            if (!Has(source, hash)) throw new UnexpectedFileException(new(Say.FileChanged, Path.GetFileName(source)));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var temporary = target + ".tmp";
            CopyChecked(source, temporary, hash);
            Did("copied into the library");
            File.Move(temporary, target, overwrite: true);
            Did("complete in the library");
            if (!Has(source, hash)) throw new UnexpectedFileException(new(Say.FileChanged, Path.GetFileName(source)));
            File.Delete(source);
            Did("removed from the game folder");
        }
        else if (!Has(target, hash)) throw new UnexpectedFileException(new(Say.FileGone, Path.GetFileName(source)));
    }

    /// <returns>The hash, or null when the file changed while it was copied. The target exists only when there is a hash.</returns>
    public static string? CopyUnchanged(string source, string target)
    {
        try
        {
            if (CopyIfUnchanged(source, target) is { } hash) return hash;
        }
        catch
        {
            TryForget(target); // Otherwise every attempt on a full disk would leave a part behind.
            throw;
        }
        Forget(target);
        return null;
    }

    static string? CopyIfUnchanged(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var before = Stamp.Of(source);
        string hash;
        using (var from = OpenShared(source))
        using (var to = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var sha = SHA256.Create())
        using (var both = new CryptoStream(to, sha, CryptoStreamMode.Write, leaveOpen: true))
        {
            from.CopyTo(both);
            both.FlushFinalBlock();
            to.Flush(flushToDisk: true);
            hash = Convert.ToHexStringLower(sha.Hash!);
        }
        return before is not null && before == Stamp.Of(source) && new FileInfo(target).Length == before.Size ? hash : null;
    }

    public static void Forget(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }

    /// <summary>For leftovers. A virus scanner can hold them for a moment, and that must not stop anything.</summary>
    public static void TryForget(string path)
    {
        try { Forget(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static void CopyChecked(string source, string target, string hash)
    {
        try
        {
            if (CopyUnchanged(source, target) != hash) throw new UnexpectedFileException(new(Say.FileIncomplete, Path.GetFileName(source)));
        }
        catch
        {
            Forget(target);
            throw;
        }
    }

    /// <summary>A link could lead a write or a delete to somewhere else.</summary>
    internal static void RefuseLinks(string path)
    {
        var folder = Path.GetDirectoryName(path)!;
        if (new DirectoryInfo(folder).LinkTarget is not null || new FileInfo(path).LinkTarget is not null)
            throw new UnexpectedFileException(new(Say.FolderIsLink, path));
    }
}

using System.Security.Cryptography;
using Crewtorch.Core;
using Crewtorch.Games;

namespace Crewtorch.Client.Files;

/// <summary>
/// The saves inside a game folder. A save there is a file or a folder, but everything that leaves this class is one
/// file, and hashes are always those of that file.
/// </summary>
public abstract class GameSaves
{
    public static GameSaves Of(Game game, SteamId player, SaveFiles files) =>
        game.Rules.Folder is { } rules ? new FolderSaves(files, rules, player) : new SingleFiles(files);

    /// <summary>
    /// The game can crash between two files, and then every file is complete although they do not belong together. So a
    /// save that was finished while the game is closed must not replace the one before it.
    /// </summary>
    public virtual bool CanBeMixed => false;

    /// <summary>A save counts as finished when it did not change for this time.</summary>
    public abstract TimeSpan Settled { get; }
    public abstract bool Exists(string path);

    /// <returns>Null when there is no save.</returns>
    public abstract Stamp? StampOf(string path);
    public abstract bool Has(string path, string hash);

    /// <returns>The hash, or null when the save changed while it was copied. The target exists only when there is a hash.</returns>
    public abstract string? CopyUnchanged(string source, string target);

    /// <summary>
    /// Puts a checked copy into the game folder under a name that must be free. The save appears there complete or not
    /// at all, and the source is removed only afterwards. Can be repeated after an interruption.
    /// </summary>
    public abstract void Place(string source, string target, string hash);

    /// <summary>Removes what <see cref="Place"/> left behind before the save became visible.</summary>
    public abstract void ForgetPlacing(string target, string hash);

    /// <summary>
    /// Moves a save out of the game folder. The original is removed only when a checked copy exists and the original is
    /// still exactly that save. Can be repeated after an interruption.
    /// </summary>
    public abstract void MoveOut(string source, string target, string hash);

    sealed class SingleFiles(SaveFiles files) : GameSaves
    {
        public override TimeSpan Settled => TimeSpan.FromSeconds(2);
        public override bool Exists(string path) => File.Exists(path);
        public override Stamp? StampOf(string path) => Stamp.Of(path);
        public override bool Has(string path, string hash) => SaveFiles.Has(path, hash);
        public override string? CopyUnchanged(string source, string target) => SaveFiles.CopyUnchanged(source, target);
        public override void Place(string source, string target, string hash) => files.Place(source, target, hash);
        public override void ForgetPlacing(string target, string hash) => SaveFiles.ForgetPlacing(target, hash);
        public override void MoveOut(string source, string target, string hash) => files.MoveOut(source, target, hash);
    }

    sealed class FolderSaves(SaveFiles files, IFolderRules rules, SteamId player) : GameSaves
    {
        const string Old = "old-";

        public override bool CanBeMixed => true;
        public override TimeSpan Settled => rules.Settled;
        public override bool Exists(string path) => Directory.Exists(path);

        /// <summary>Contains the time and size of every file, so that no change can be missed.</summary>
        public override Stamp? StampOf(string path)
        {
            if (!Exists(path)) return null;
            var (size, last) = (0L, default(DateTimeOffset));
            using var all = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var entry in Safely(path, () => FolderPackage.Entries(path).OrderBy(e => e.FullName, StringComparer.Ordinal).ToList()))
            {
                var file = entry as FileInfo;
                if (file is not null) (size, last) = (size + file.Length, file.LastWriteTimeUtc > last ? file.LastWriteTimeUtc : last);
                all.AppendData(System.Text.Encoding.UTF8.GetBytes(FormattableString.Invariant($"{Path.GetRelativePath(path, entry.FullName)}\n{file?.Length}\n{file?.LastWriteTimeUtc.Ticks}\n")));
            }
            return new(size, last, Convert.ToHexStringLower(all.GetHashAndReset()));
        }

        public override bool Has(string path, string hash) => Exists(path) && Pack(path, Stream.Null) == hash;

        string Pack(string folder, Stream to)
        {
            using var sha = SHA256.Create();
            using (var both = new CryptoStream(to, sha, CryptoStreamMode.Write, leaveOpen: true)) Safely(folder, () => { FolderPackage.Pack(folder, rules, both, player); return true; });
            return Convert.ToHexStringLower(sha.Hash!);
        }

        static T Safely<T>(string folder, Func<T> work)
        {
            try { return work(); }
            catch (BadPackageException) { throw new UnexpectedFileException(new(Say.FolderDoesNotFit, Path.GetFileName(folder))); }
        }

        public override string? CopyUnchanged(string source, string target)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var before = StampOf(source) ?? throw new FileNotFoundException(null, source);
                string hash;
                using (var to = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    hash = Pack(source, to);
                    to.Flush(flushToDisk: true);
                }
                if (StampOf(source) == before) return hash;
            }
            catch
            {
                SaveFiles.TryForget(target);
                throw;
            }
            SaveFiles.Forget(target);
            return null;
        }

        static string Beside(string path, string name) => Path.Combine(Path.GetDirectoryName(path)!, SaveFiles.TemporaryPrefix + name + ".tmp");
        static string Coming(string target, string hash) => Beside(target, hash[..16]);

        public override void ForgetPlacing(string target, string hash)
        {
            try { Forget(Coming(target, hash)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        public override void Place(string source, string target, string hash)
        {
            SaveFiles.RefuseLinks(target);
            Sweep(target);
            var temporary = Coming(target, hash);
            if (Exists(target))
            {
                // Only possible when an earlier attempt got this far: the name was free when it was chosen.
                if (!Has(target, hash)) throw new UnexpectedFileException(new(Say.NameTaken, Path.GetFileName(target)));
            }
            else
            {
                Forget(temporary);
                try
                {
                    using (var package = SaveFiles.OpenShared(source))
                        try { FolderPackage.Unpack(package, temporary, rules, player); }
                        catch (BadPackageException) { throw new UnexpectedFileException(new(Say.FilesDoNotFit)); }
                    if (!Has(temporary, hash)) throw new UnexpectedFileException(new(Say.FileIncomplete, Path.GetFileName(source)));
                }
                catch
                {
                    ForgetPlacing(target, hash);
                    throw;
                }
                files.Did("copied into the game folder");
                Directory.Move(temporary, target);
                files.Did("visible in the game folder");
            }
            Forget(temporary);
            SaveFiles.Forget(source);
            files.Did("source removed");
        }

        public override void MoveOut(string source, string target, string hash)
        {
            SaveFiles.RefuseLinks(source);
            if (Exists(source))
            {
                var temporary = target + ".tmp";
                if (CopyUnchanged(source, temporary) != hash)
                {
                    SaveFiles.Forget(temporary);
                    throw new UnexpectedFileException(new(Say.FileChanged, Path.GetFileName(source)));
                }
                files.Did("copied into the library");
                File.Move(temporary, target, overwrite: true);
                files.Did("complete in the library");
                if (!Has(source, hash)) throw new UnexpectedFileException(new(Say.FileChanged, Path.GetFileName(source)));
                // In one step, so the game never sees a folder that is half deleted.
                Directory.Move(source, Beside(source, Old + Guid.NewGuid().ToString("N")));
                files.Did("removed from the game folder");
            }
            else if (!SaveFiles.Has(target, hash)) throw new UnexpectedFileException(new(Say.FileGone, Path.GetFileName(source)));
            Sweep(source);
        }

        /// <summary>
        /// Deletes what was moved out. All of it is in the library already, so it does not matter if another program still
        /// holds a file. The next step tries again.
        /// </summary>
        static void Sweep(string save)
        {
            var folder = Path.GetDirectoryName(save)!;
            if (!Directory.Exists(folder)) return;
            foreach (var old in Directory.EnumerateDirectories(folder, SaveFiles.TemporaryPrefix + Old + "*").ToList())
                try { Forget(old); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        /// <summary>Only for folders with the names above. Nobody else uses them.</summary>
        static void Forget(string folder)
        {
            if (!Directory.Exists(folder)) return;
            // Windows does not delete files that are marked as read-only.
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                if (file.IsReadOnly) file.IsReadOnly = false;
            Directory.Delete(folder, recursive: true);
        }
    }
}

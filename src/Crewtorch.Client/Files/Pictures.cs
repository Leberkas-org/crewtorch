using System.Collections.Immutable;
using System.Security.Cryptography;
using Crewtorch.Client.Server;

namespace Crewtorch.Client.Files;

/// <summary>
/// The pictures of the crew on this PC, named by their SHA-256. They are only decoration, so whatever goes wrong here
/// must not matter to anybody. One task may load while others ask for files.
/// </summary>
public sealed class Pictures
{
    readonly string folder;
    volatile ImmutableHashSet<string> ready = [], useless = [];
    bool isTidy;

    public Pictures(string folder)
    {
        this.folder = folder;
        try { ready = [.. Directory.EnumerateFiles(folder).Select(f => Path.GetFileName(f)).Where(IsHash)]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // They are loaded again.
    }

    /// <returns>Null when the picture is not here, or not yet.</returns>
    public string? FileOf(string? hash) => hash is not null && ready.Contains(hash) ? PathOf(hash) : null;

    public bool NeedsWork(ImmutableHashSet<string> wanted) => !isTidy || wanted.Any(IsMissing);

    /// <summary>Loads what is missing. The first time it also removes what nobody uses any more.</summary>
    /// <exception cref="ServerUnreachableException">The rest can be loaded later.</exception>
    public async Task Load(ImmutableHashSet<string> wanted, Func<string, CancellationToken, Task<byte[]>> load, CancellationToken stop)
    {
        if (!isTidy)
        {
            isTidy = true;
            foreach (var unused in ready.Except(wanted))
            {
                ready = ready.Remove(unused);
                SaveFiles.Forget(PathOf(unused));
            }
        }
        foreach (var hash in wanted.Where(IsMissing))
        {
            byte[] image;
            try { image = await load(hash, stop); }
            catch (RefusedException)
            {
                useless = useless.Add(hash);
                continue;
            }
            if (Convert.ToHexStringLower(SHA256.HashData(image)) != hash)
            {
                useless = useless.Add(hash);
                continue;
            }
            Directory.CreateDirectory(folder);
            var next = PathOf(hash) + ".tmp";
            await File.WriteAllBytesAsync(next, image, stop);
            File.Move(next, PathOf(hash), overwrite: true);
            ready = ready.Add(hash);
        }
    }

    bool IsMissing(string hash) => IsHash(hash) && !ready.Contains(hash) && !useless.Contains(hash);

    string PathOf(string hash) => Path.Combine(folder, hash);

    /// <summary>The names come from the server and become file names.</summary>
    static bool IsHash(string name) => name.Length == 64 && name.All(char.IsAsciiHexDigitLower);
}

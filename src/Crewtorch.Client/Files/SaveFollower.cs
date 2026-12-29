using Crewtorch.Core;
using Crewtorch.Games;

namespace Crewtorch.Client.Files;

public abstract record Sighting
{
    /// <summary>The file is exactly what is already known.</summary>
    public sealed record Known : Sighting;

    /// <summary>Something is going on. Look again soon.</summary>
    public sealed record Busy : Sighting;

    public sealed record Finished(string Copy, string Hash, Stamp Stamp, SaveInfo Info) : Sighting;

    /// <summary>The file no longer looks like the shared world.</summary>
    /// <param name="Reason">One of <see cref="Say"/>.</param>
    public sealed record Doubtful(string Reason, Stamp? Stamp, bool IsIncomplete = false) : Sighting;
}

/// <summary>
/// Looks at one placed save again and again. A save counts as finished when it did not change for a moment and is a
/// valid save. Works without the game's log and without file system events, which can get lost.
/// </summary>
public sealed class SaveFollower(string path, IGameRules rules, GameSaves saves, TimeProvider clock)
{
    public static readonly TimeSpan MissingFor = TimeSpan.FromSeconds(10);

    Stamp? last;
    DateTimeOffset since = clock.GetUtcNow();
    bool seen;
    Sighting.Doubtful? doubt;

    /// <param name="accepted">A doubtful file the player has confirmed.</param>
    public Sighting Look(Stamp knownStamp, string knownHash, SaveInfo knownInfo, Stamp? accepted, Func<string> newCopy)
    {
        var now = clock.GetUtcNow();
        Stamp? stamp;
        try
        {
            stamp = saves.StampOf(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new Sighting.Busy();
        }
        if (stamp == knownStamp) return new Sighting.Known();
        if (!seen || stamp != last)
        {
            (last, since, seen, doubt) = (stamp, now, true, null);
            return new Sighting.Busy();
        }
        if (now - since < (stamp is null ? MissingFor : saves.Settled)) return new Sighting.Busy();
        if (stamp is null) return new Sighting.Doubtful(Say.SaveMissing, null);

        if (doubt is not null && stamp != accepted) return doubt;

        var copy = newCopy();
        try
        {
            if (saves.CopyUnchanged(path, copy) is not { } hash) return new Sighting.Busy();
            SaveInfo? info;
            using (var file = File.OpenRead(copy)) info = rules.Read(file);
            if (hash == knownHash) { SaveFiles.Forget(copy); return new Sighting.Finished("", hash, stamp, knownInfo); }
            if (info is null) { SaveFiles.Forget(copy); return doubt = new(Say.SaveIncomplete, stamp, IsIncomplete: true); }
            var endIsMissing = knownInfo.EndIsKnown && !info.EndIsKnown;
            if ((rules.IsSameWorld(knownInfo, info) && !endIsMissing) || stamp == accepted) return new Sighting.Finished(copy, hash, stamp, info);
            SaveFiles.Forget(copy);
            return doubt = new(info.Kind != knownInfo.Kind || info.Mark != knownInfo.Mark
                ? Say.OtherWorldInPlace
                : endIsMissing && info.Progress >= knownInfo.Progress
                ? Say.EndsDifferently
                : Say.ProgressIsOlder, stamp);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException || (e is IOException && !IsDiskFull(e)))
        {
            // The game is replacing the file right now.
            since = now;
            return new Sighting.Busy();
        }
    }

    public static bool IsDiskFull(Exception e) => e is IOException && (e.HResult & 0xFFFF) is 0x27 or 0x70 or 28;
}

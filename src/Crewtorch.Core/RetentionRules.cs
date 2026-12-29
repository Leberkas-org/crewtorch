using System.Collections.Immutable;

namespace Crewtorch.Core;

public sealed record RetentionSettings(int Runs = 10, int SideCopyDays = 30);

public static class RetentionRules
{
    public static ImmutableList<VersionId> Expired(WorldState state, RetentionSettings settings, DateTimeOffset now)
    {
        // A pushed side copy counts from the push, so it is ordered by KindSince and not by CreatedAt.
        var oldRuns = state.Versions
            .Where(v => v.Kind != VersionKind.SideCopy)
            .Reverse()
            .OrderByDescending(v => v.KindSince)
            .Skip(settings.Runs);
        var oldSideCopies = state.Versions
            .Where(v => v.Kind == VersionKind.SideCopy && now - v.KindSince > TimeSpan.FromDays(settings.SideCopyDays));
        return [.. oldRuns.Concat(oldSideCopies).Where(v => !v.Pinned && v.Id != state.Head).Select(v => v.Id)];
    }
}

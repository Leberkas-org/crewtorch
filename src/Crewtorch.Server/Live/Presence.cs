using Crewtorch.Core;
using Crewtorch.Protocol;

namespace Crewtorch.Server.Live;

readonly record struct SeenHost(HostActivity Activity, int? Players, DateTimeOffset? LastSaveAt, DateTimeOffset? LastContactAt);

/// <summary>What the apps of the hosts have reported. Only in memory: it never decides about a session.</summary>
sealed class Presence(TimeProvider clock)
{
    public static readonly TimeSpan OfflineAfter = TimeSpan.FromSeconds(90), UnknownAfterStart = TimeSpan.FromMinutes(2);

    sealed record Entry(Guid Device, HostActivity Activity, int? Players, DateTimeOffset? LastSaveAt, DateTimeOffset Contact);

    readonly DateTimeOffset startedAt = clock.GetUtcNow();
    readonly Dictionary<SessionId, Entry> entries = [];
    readonly Lock gate = new();

    public void Started(SessionId session, Guid device)
    {
        lock (gate) entries[session] = new(device, HostActivity.Preparing, null, null, clock.GetUtcNow());
    }

    public void Report(HostStatus status, Guid device)
    {
        lock (gate)
            entries[new(status.SessionId)] = new(device, status.Activity, status.Players, status.LastSaveAt, clock.GetUtcNow());
    }

    /// <summary>Any sign of life from the device a host plays on.</summary>
    public void Contact(Guid device)
    {
        lock (gate)
            foreach (var (session, entry) in entries.Where(e => e.Value.Device == device).ToList())
                entries[session] = entry with { Contact = clock.GetUtcNow() };
    }

    public void Ended(SessionId session)
    {
        lock (gate) entries.Remove(session);
    }

    public SeenHost Of(SessionId session, DateTimeOffset lastKnownContact)
    {
        var now = clock.GetUtcNow();
        Entry? entry;
        lock (gate) entry = entries.GetValueOrDefault(session);
        if (entry is null)
            return new(now - startedAt < UnknownAfterStart ? HostActivity.Unknown : HostActivity.Offline, null, null, lastKnownContact);
        return now - entry.Contact >= OfflineAfter
            ? new(HostActivity.Offline, null, entry.LastSaveAt, entry.Contact)
            : new(entry.Activity, entry.Players, entry.LastSaveAt, null);
    }
}

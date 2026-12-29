namespace Crewtorch.Core;

/// <param name="BasedOn">The version the local save continues.</param>
/// <param name="Session">The session this PC believes it holds.</param>
public sealed record LocalCopy(VersionId BasedOn, bool HasUnsentChanges, SessionId? Session);

public enum CopyStatus { NothingToSend, CanUpload, Mismatch }

/// <remarks>A commit whose answer was lost must be repeated first. Otherwise it looks like a moved head.</remarks>
public static class MismatchRules
{
    public static CopyStatus Check(LocalCopy local, WorldState server)
    {
        if (!local.HasUnsentChanges) return CopyStatus.NothingToSend;
        return local.Session is { } session && server.Session?.Id == session && local.BasedOn == server.Head
            ? CopyStatus.CanUpload
            : CopyStatus.Mismatch;
    }
}

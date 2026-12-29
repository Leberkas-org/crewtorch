using Crewtorch.Protocol;

namespace Crewtorch.Client.Worlds;

/// <summary>The one thing to do next.</summary>
public abstract record NextStep
{
    /// <summary>Nothing can be done until something changes.</summary>
    public sealed record Wait(string? For = null) : NextStep;
    public sealed record SendRequest(Request Request) : NextStep;
    public sealed record GiveUpRequest(string Why) : NextStep;
    public sealed record Download(Guid VersionId) : NextStep;
    public sealed record Place : NextStep;
    public sealed record AskAboutOlderGame : NextStep;
    public sealed record PrepareCommit(Outgoing Save, bool AsSideCopy) : NextStep;
    public sealed record Upload(Outgoing Save) : NextStep;
    public sealed record AskToHandBack(Guid SessionId, Guid LastVersionId) : NextStep;
    public sealed record AcceptTakeover : NextStep;
    public sealed record MoveOut : NextStep;
    public sealed record UndoPlacing : NextStep;

    /// <summary>A hand-back whose answer is missing, but the player went on playing.</summary>
    public sealed record CheckHandBack(Guid SessionId) : NextStep;

    /// <summary>I am hosting, but the server's version is not the one my save continues.</summary>
    public sealed record CheckHead(Guid SessionId) : NextStep;
}

/// <param name="World">The newest state from the server, or null while it is not known.</param>
/// <param name="IsRemoved">The server is reachable and does not know this world for this player any more.</param>
/// <param name="IsSettled">The placed file is exactly what the notes say.</param>
/// <param name="InstalledBuild">Null when it is unknown.</param>
/// <param name="SlotIsUsed">While placing: the file is already in the game folder.</param>
/// <param name="Library">Whether the server still has the version that was handed back last.</param>
public sealed record Situation(
    Notes Notes, World? World, bool IsOnline, bool IsRemoved, bool GameRuns, bool IsSettled, bool UploadOnlyAtEnd,
    string? InstalledBuild, DateTimeOffset Now, bool SlotIsUsed = false, LibraryCheck Library = LibraryCheck.Known);

public enum LibraryCheck { Unknown, Known, Lost }

/// <summary>
/// Decides what happens next. It has no memory and touches nothing, so after a crash the same notes lead to the same step.
/// </summary>
public static class Planner
{
    /// <summary>After this time the player no longer expects a click on Host to work.</summary>
    public static readonly TimeSpan HostingPatience = TimeSpan.FromMinutes(2);

    public static NextStep Next(Situation s)
    {
        var n = s.Notes;

        // An interrupted file step comes first, because everything else relies on where the files are.
        if (n.Step == FileStep.Placing)
            // Once the file is there, the game may have loaded it, and then it must be followed.
            return s.SlotIsUsed ? new NextStep.Place()
                : n.HandBack ? new NextStep.UndoPlacing()
                : s.GameRuns ? new NextStep.Wait("Close the game to finish placing the world.") : new NextStep.Place();
        if (n.Step == FileStep.MovingOut) return s.GameRuns ? new NextStep.Wait("Close the game to finish moving the world.") : new NextStep.MoveOut();

        if (n.Pending is { } pending) return ForRequest(s, pending);

        if (!n.Queue.IsEmpty)
        {
            if (ForUpload(s, n.Queue[0]) is { } upload) return upload;
        }
        else if (n.SessionId is { } mine && (s.IsRemoved || (s.World is { } world && world.Hosting?.SessionId != mine)))
        {
            // Somebody took over. A save that is not finished yet still belongs to the side copies.
            if (n.Placed is not null && !s.IsSettled) return new NextStep.Wait();
            return new NextStep.AcceptTakeover();
        }

        if (n.SessionId is { } session) return WhileHosting(s, session);

        // A decision is open: everything stays where it is.
        if (n.Choice is not null || n.Doubt is not null || !n.Queue.IsEmpty) return new NextStep.Wait();
        if (n.Placed is null) return new NextStep.Wait();
        return s.GameRuns ? new NextStep.Wait("This is no longer the shared world. Close the game.")
            : s.IsSettled ? new NextStep.MoveOut()
            : new NextStep.Wait();
    }

    static NextStep ForRequest(Situation s, Request pending)
    {
        if (s.IsRemoved) return new NextStep.GiveUpRequest("You no longer have access to this world.");
        if (!s.IsOnline) return new NextStep.Wait("Waiting for the server.");
        if (pending is Request.Take or Request.Replace)
        {
            var (session, askedAt) = pending is Request.Take take ? (take.SessionId, take.AskedAt)
                : pending is Request.Replace replace ? (replace.SessionId, replace.AskedAt) : default;
            // It may have worked without the answer arriving. Then asking again returns that answer.
            if (s.World?.Hosting?.SessionId != session)
            {
                if (s.Now - askedAt > HostingPatience) return new NextStep.GiveUpRequest("The server did not answer in time. Click Host again if you still want to.");
                // Hosting ends with a new library copy, so the old one must not be the only one of its kind.
                if (s.Library == LibraryCheck.Unknown) return new NextStep.Wait("Checking that the server has your last save.");
                if (s.Library == LibraryCheck.Lost) return new NextStep.GiveUpRequest("Decide first what happens with the save the server does not know.");
            }
        }
        if (pending is Request.Return back && s.Notes.Placed is not null)
        {
            if (s.GameRuns || !s.Notes.Queue.IsEmpty) return new NextStep.CheckHandBack(back.SessionId);
            if (!s.IsSettled) return new NextStep.Wait();
        }
        return new NextStep.SendRequest(pending);
    }

    static NextStep? ForUpload(Situation s, Outgoing first)
    {
        if (s.IsRemoved) return new NextStep.Wait("You no longer have access to this world. Your save is kept on this PC.");
        if (!s.IsOnline || s.World is not { } world) return new NextStep.Wait("Your save is uploaded as soon as the server can be reached.");
        if (first.RequestId is not null) return new NextStep.Upload(first);

        var isHost = s.Notes.SessionId is { } mine && world.Hosting?.SessionId == mine;
        if (s.UploadOnlyAtEnd && s.GameRuns && isHost) return null;
        return new NextStep.PrepareCommit(first, AsSideCopy: !isHost || world.Head.Id != s.Notes.BasedOn);
    }

    static NextStep WhileHosting(Situation s, Guid session)
    {
        var n = s.Notes;
        if (n.Doubt is not null) return new NextStep.Wait();
        // Normally only the host changes the head. After a restored backup the server can have an older one.
        if (s.IsOnline && s.World is { } world && world.Hosting?.SessionId == session && world.Head.Id != n.BasedOn && n.Queue.IsEmpty && (n.Placed is null || s.IsSettled))
            return new NextStep.CheckHead(session);
        if (n.Placed is null)
        {
            if (n.Incoming is { } incoming && incoming.VersionId == n.Wanted)
            {
                if (n.HandBack) return Return(s, session);
                if (!n.PlaceInOlderGame && Games.SteamLibrary.IsOlder(s.InstalledBuild, incoming.GameBuild)) return new NextStep.AskAboutOlderGame();
                return s.GameRuns ? new NextStep.Wait("Close the game, so the world can be placed.") : new NextStep.Place();
            }
            if (n.HandBack) return Return(s, session);
            return s.IsOnline && n.Wanted is { } wanted ? new NextStep.Download(wanted) : new NextStep.Wait("Waiting for the server.");
        }
        if (!n.HandBack || s.GameRuns || !s.IsSettled || !n.Queue.IsEmpty) return new NextStep.Wait();
        return Return(s, session);
    }

    static NextStep Return(Situation s, Guid session) =>
        s.IsOnline ? new NextStep.AskToHandBack(session, s.Notes.BasedOn!.Value) : new NextStep.Wait("The world is handed back as soon as the server can be reached.");
}

using Crewtorch.Core;
using Crewtorch.Games;
using Crewtorch.Protocol;

namespace Crewtorch.Client.Worlds;

public enum Phase
{
    /// <summary>Nothing to do on this PC.</summary>
    Idle,
    Taking,
    Downloading,
    Placing,

    /// <summary>In the game folder, game closed, everything uploaded.</summary>
    Ready,
    Playing,
    Uploading,
    HandingBack,
    MovingOut,

    /// <summary>Only a person can decide how it goes on.</summary>
    NeedsDecision,
    Problem,
}

public enum Question
{
    None,

    /// <summary>Two versions: push mine or pull theirs.</summary>
    PushOrPull,

    /// <summary>The file in the game folder may not be the shared world any more.</summary>
    IsItTheSharedWorld,

    /// <summary>The save is not complete. The only answer is to go on with the last good version.</summary>
    ContinueWithLastSave,

    /// <summary>The world was saved by a newer version of the game.</summary>
    PlaceInOlderGame,

    /// <summary>The server does not know the last version this PC handed back.</summary>
    OfferLibraryCopy,

    /// <summary>The player lost access while a save was waiting. It can only stay on this PC.</summary>
    StopFollowing,
}

/// <summary>What the player sees about one world on this PC.</summary>
/// <param name="World">Null while the server has not told anything yet.</param>
/// <param name="Hint">Which entry to load in the game.</param>
/// <param name="Mine">The side copy that is waiting for a decision.</param>
public sealed record WorldStatus(
    Guid WorldId, Guid GroupId, World? World, Phase Phase, bool IsMine, Sentence? Message = null, Sentence? Hint = null, double? Progress = null,
    Question Question = Question.None, Guid? Mine = null, bool HasUnsentSave = false, LiveDetails? Live = null);

using Crewtorch.Client.Worlds;
using Crewtorch.Core;
using Crewtorch.Protocol;

namespace Crewtorch.Desktop.Models;

public enum Act { None, Host, StopHosting, KeepHosting, TakeOver, Decide, Cancel, StartGame, Update }

/// <summary>What the app shows about one shared save, and the one thing that makes sense now.</summary>
/// <param name="Main">Offered as the big button. <see cref="IsPossible"/> is false when it only shows what would come later.</param>
/// <param name="Why">Says why the main action is not possible, or what to do instead.</param>
/// <param name="Second">Less important, only on the page of the save.</param>
public sealed record Face(string Title, string Text, Act Main = Act.None, bool IsPossible = true, string? Why = null, Act Second = Act.None, double? Progress = null)
{
    /// <summary>Decides nothing about syncing. It only puts the state of the client into words.</summary>
    /// <param name="isMeAdmin">Admins may also take over from somebody who is busy.</param>
    /// <param name="hasPlayed">The player has played since hosting began, so the next thing is to stop hosting.</param>
    public static Face Of(WorldStatus status, SteamId me, bool isMeAdmin, bool isOnline, bool knowsGame, bool hasPlayed, Texts t, DateTimeOffset now)
    {
        var message = status.Message is { } sentence ? t.Say(sentence) : null;
        if (!knowsGame) return new(t["oldApp"], t["oldAppText"], Act.Update);

        if (status.Phase == Phase.NeedsDecision)
            return status.Question == Question.PushOrPull ? new(t["two"], t["twoText"], Act.Decide) : new(t["open"], message ?? "", Act.Decide);

        if (status.IsMine || status.HasUnsentSave || status.Phase is not (Phase.Idle or Phase.Problem)) return OfMyPc(status, isOnline, hasPlayed, message, t, now);

        if (status.World is not { } world)
            return isOnline ? new(t["loadingState"], message ?? "") : new(t["unknownState"], message ?? t["unknownStateText"], Act.Host, false, t["offline"]);
        // A finished takeover or an old copy in the game folder matters more than the usual advice.
        return world.Hosting is { } hosting ? OfHost(hosting, me, isMeAdmin, isOnline, message, t, now)
            : new(status.Phase == Phase.Problem ? t["failed"] : t["free"], message ?? t["freeText"], Act.Host, isOnline, isOnline ? null : t["offline"]);
    }

    static Face OfMyPc(WorldStatus status, bool isOnline, bool hasPlayed, string? message, Texts t, DateTimeOffset now)
    {
        var world = status.World;
        var lastSave = world?.Head is { } head && hasPlayed ? t["mineText", t.Ago(head.CreatedAt, now)] : t["mineTextNone"];
        switch (status.Phase)
        {
            case Phase.Taking: return new(t["taking"], message ?? "", Act.Host, false);
            case Phase.Downloading: return new(t["downloading"], message ?? t["downloadingText"], Act.Cancel, Progress: status.Progress ?? 0);
            case Phase.Placing: return new(t["placing"], message ?? "", Act.Cancel);
            case Phase.MovingOut: return new(t["movingOut"], message ?? "", Act.Host, false);
            case Phase.Playing:
                return new(status.Live?.Players is > 1 and var players ? t["mineWith", players] : t["mine"], message ?? (isOnline ? lastSave : t["safeText"]), Act.StopHosting, false, t["whyMine"]);
            case Phase.Ready when hasPlayed: return new(t["waiting"], message ?? t["waitingText"], Act.StopHosting, Second: Act.StartGame);
            case Phase.Ready: return new(t["ready"], message ?? (status.Hint is { } hint ? t.Say(hint) : ""), Act.StartGame, Second: Act.StopHosting);
        }
        if (!isOnline) return new(t["safe"], t["safeText"], Act.StopHosting, false, t["offline"]);
        if (status.Phase == Phase.Problem)
            return new(status.HasUnsentSave ? t["failedUpload"] : t["failed"], message ?? "", status.IsMine ? Act.StopHosting : Act.None, status.IsMine && !status.HasUnsentSave);
        if (status.Phase == Phase.HandingBack && !status.HasUnsentSave) return new(t["stopping"], message ?? "", Act.KeepHosting);
        return new(t["uploading"], message ?? t["uploadingText"], Act.StopHosting, false, Progress: status.Progress);
    }

    static Face OfHost(Hosting hosting, SteamId me, bool isMeAdmin, bool isOnline, string? message, Texts t, DateTimeOffset now)
    {
        var host = NameOf(hosting.Host);
        var isMe = hosting.Host.SteamId == me.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var isFree = hosting.Activity is HostActivity.Offline or HostActivity.Idle;
        var admin = isMeAdmin && isOnline ? Act.TakeOver : Act.None;
        if (isMe) return new(t["otherPc"], message ?? t["otherPcText"], Act.TakeOver, isOnline && (isFree || isMeAdmin), isOnline ? null : t["offline"]);
        switch (hosting.Activity)
        {
            case HostActivity.Playing:
                var saved = hosting.LastSaveAt is { } at ? t["lastSave", t.Ago(at, now)] + " " : "";
                return new(hosting.Players is > 1 and var players ? t["playingWith", host, players] : t["playing", host], message ?? saved + t["playingText", host], Act.StartGame, Why: t["whyJoin", host], Second: admin);
            case HostActivity.Preparing: return new(t["preparing", host], message ?? t["preparingText"], Second: admin);
            case HostActivity.Uploading: return new(t["sending", host], message ?? t["sendingText"], Second: admin);
            case HostActivity.Unknown: return new(t["unknown", host], message ?? t["unknownText", host], Second: admin);
            case HostActivity.Idle: return new(t["idle", host], message ?? t["idleText", host], Act.TakeOver, isOnline, isOnline ? null : t["offline"]);
            default: return new(t["gone", host], message ?? t["goneText", host, t.Ago(hosting.LastContactAt ?? hosting.StartedAt, now)], Act.TakeOver, isOnline, isOnline ? null : t["offline"]);
        }
    }

    public static string NameOf(Player player) => player.DisplayName ?? player.SteamId;
}

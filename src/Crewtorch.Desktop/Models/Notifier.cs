using Crewtorch.Client;
using Crewtorch.Client.Worlds;
using Crewtorch.Core;

namespace Crewtorch.Desktop.Models;

/// <summary>A message in the corner of the screen. A click opens the save.</summary>
public sealed record Toast(string Title, string Text, Guid World);

/// <summary>Finds what is worth telling in the changes. Failures, takeovers and decisions cannot be turned off.</summary>
public sealed class Notifier
{
    readonly HashSet<Guid> failing = [];

    public IEnumerable<Toast> Compare(ClientState before, ClientState after, string me, Settings settings, Texts t)
    {
        foreach (var (id, now) in after.Worlds)
        {
            var was = before.Worlds.GetValueOrDefault(id);
            var name = now.World?.Name ?? was?.World?.Name ?? t["aSave"];
            if (now.Question != Question.None && was?.Question != now.Question)
                yield return new(t["toastDecide", name], now.Message is { } reason ? t.Say(reason) : now.Question == Question.PushOrPull ? t["two"] + "." : "", id);

            if (now.Message is { Text: Say.TakenOverBy } taken && !taken.Equals(was?.Message))
                yield return new(t["toastTakenBy", taken.Values[0], name], t["toastTakenText"], id);
            else if (now.Message is { Text: Say.SafeNotContinued } && !now.Message.Equals(was?.Message) && now.Question == Question.None)
                yield return new(t["toastTaken", name], t["toastTakenText"], id);

            // The client tries again and again. One message per trouble is enough.
            if (now.Phase == Phase.Problem && (now.IsMine || now.HasUnsentSave))
            {
                if (failing.Add(id)) yield return new(t["toastFailed", name], t["toastFailedText", now.Message is { } why ? t.Say(why) : ""], id);
            }
            else if (!now.HasUnsentSave && now.Phase is Phase.Idle or Phase.Ready or Phase.Playing) failing.Remove(id);

            if (!before.HasSnapshot || !after.HasSnapshot || was?.World is not { } old || now.World is not { } world) continue;
            if (settings.TellWhenHosting && world.Hosting is { } hosting && hosting.SessionId != old.Hosting?.SessionId && hosting.Host.SteamId != me)
                yield return new(t["toastHosting", Face.NameOf(hosting.Host), name], t["toastHostingText"], id);
            if (settings.TellWhenFree && world.Hosting is null && old.Hosting is { } last && last.Host.SteamId != me)
                yield return new(t["toastFree", name], t["toastFreeText"], id);
        }
    }
}

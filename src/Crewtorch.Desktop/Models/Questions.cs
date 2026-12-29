using Crewtorch.Client;
using Crewtorch.Client.Server;
using Crewtorch.Client.Worlds;
using Crewtorch.Core;
using Crewtorch.Protocol;

namespace Crewtorch.Desktop.Models;

/// <summary>Every question the app asks. None of them does anything before a button is clicked.</summary>
static class Questions
{
    /// <summary>The question that belongs to the decision that is open for a save.</summary>
    public static async Task<QuestionModel?> Open(AppModel app, WorldModel world)
    {
        var (t, name) = (app.Texts, world.Name);
        ActModel later = new(t["later"], app.CloseQuestion);
        ActModel Answer(string label, Wish wish, Look look = Look.Normal) => new(label, () => app.Answer(world, wish), look);
        var reason = world.Status.Message is { } message ? t.Say(message) : "";
        switch (world.Status.Question)
        {
            case Question.PushOrPull: return await Two(app, world);
            case Question.IsItTheSharedWorld:
                return new(t["qWrong", name], [reason, t["qWrongText"]],
                    [later, Answer(t["yesShared"], new Wish.ItIsTheSharedWorld()), Answer(t["noOther"], new Wish.ItIsAnotherWorld(), Look.Main)]);
            case Question.ContinueWithLastSave:
                return new(t["qHalf"], [t["qHalfText"]], [later, Answer(t["useLast"], new Wish.ItIsAnotherWorld(), Look.Main)]);
            case Question.PlaceInOlderGame:
                return new(t["qOld"], [t["qOldText", world.GameName]],
                    [Answer(t["anyway"], new Wish.PlaceInOlderGame(), Look.Danger), Answer(t["stopHosting"], new Wish.HandBack()), new(t["close"], app.CloseQuestion, Look.Main)]);
            case Question.OfferLibraryCopy:
                return new(t["qLib"], [t["qLibText"]],
                    [later, Answer(t["forget"], new Wish.ForgetLibraryCopy()), Answer(t["upload"], new Wish.UploadLibraryCopy(), Look.Main)]);
            case Question.StopFollowing:
                return new(t["qOut", name], [t["qOutText"]], [later, Answer(t["stopSharing"], new Wish.StopFollowing(), Look.Main)]);
            default: return null;
        }
    }

    static async Task<QuestionModel?> Two(AppModel app, WorldModel world)
    {
        var t = app.Texts;
        var versions = await app.Client!.Api.Versions(world.Status.GroupId, world.Id);
        if (world.Status.Mine is not { } mineId) return null; // Answered in the meantime.
        // Which version is the current one and who is hosting must not come from an old state.
        if (world.Status.World is not { } shared) throw new ServerUnreachableException(new(Say.CannotReachNow));
        var (mine, theirs) = (versions.Find(v => v.Id == mineId), versions.Find(v => v.Id == shared.Head.Id) ?? shared.Head);
        var author = Face.NameOf(theirs.Author);
        var host = shared.Hosting is { } hosting ? Face.NameOf(hosting.Host) : null;
        return new(t["qTwo"], [t["qTwoText"]], [new(t["later"], app.CloseQuestion)],
        [
            Card(app, world, t["myVersion"], mine, new(t["useMine"], () => app.Answer(world, new Wish.PushMine()), isEnabled: mine is not null && host is null),
                host is null ? null : t["possibleWhen", host]),
            Card(app, world, t["versionOf", author], theirs, new(t["useTheirs", author], () => app.Answer(world, new Wish.PullTheirs())), null),
        ]);
    }

    static VersionCard Card(AppModel app, WorldModel world, string title, Protocol.Version? version, ActModel choose, string? why) =>
        version is null ? new(title, "", null, "", choose, why)
        : new(title, app.Texts.When(version.CreatedAt, app.Now), world.Played(version) is { } played ? app.Texts["playedFor", played] : null, app.Texts.Size(version.Files.Sum(f => f.Size)), choose, why);

    public static QuestionModel StopHosting(AppModel app, WorldModel world) => new(app.Texts["qBack", world.Name], [app.Texts["qBackText"]],
        [new(app.Texts["keep"], app.CloseQuestion), new(app.Texts["stopHosting"], () => app.Answer(world, new Wish.HandBack()), Look.Main)]);

    public static QuestionModel? TakeOver(AppModel app, WorldModel world)
    {
        if (world.Status.World is not { Hosting: { } hosting } shared) return null;
        var (t, host) = (app.Texts, Face.NameOf(hosting.Host));
        var contact = hosting.Activity == HostActivity.Offline ? t["qTakeContact", host, t.Ago(hosting.LastContactAt ?? hosting.StartedAt, app.Now)] : world.Title + ".";
        return new(t["qTake", host], [$"{contact} {t["qTakeSave", host, t.When(shared.Head.CreatedAt, app.Now)]}", t["qTakeSafe", host]],
            // The session is the one the player saw. If somebody else hosts by then, the server refuses.
            [new(t["waitFor", host], app.CloseQuestion), new(t["takeOver"], () => app.Answer(world, new Wish.TakeOver(hosting.SessionId)), Look.Main)]);
    }

    public static QuestionModel Confirm(AppModel app, string title, string text, string yes, Func<Task> run, Look look = Look.Danger, string? no = null) => new(title, [text],
        [new(no ?? app.Texts["cancel"], app.CloseQuestion), new(yes, async () => { if (await app.Try(run)) app.CloseQuestion(); }, look)]);
}

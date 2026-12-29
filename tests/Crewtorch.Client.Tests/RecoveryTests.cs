using Crewtorch.Client.Files;
using Crewtorch.Client.Worlds;
using Crewtorch.Core;
using Crewtorch.Protocol;
using Crewtorch.Server.Tests;
using MongoDB.Driver;

namespace Crewtorch.Client.Tests;

/// <summary>Rare orders of events in which progress could get lost or a world could get stuck.</summary>
public class RecoveryTests(Mongo mongo) : ScenarioTests(mongo)
{
    Task Online() => anna.Until(world, s => s.World is not null && anna.Client.State.IsOnline, "online");
    async Task Has(uint progress, VersionKind kind = VersionKind.Run) =>
        Assert.Contains(await anna.Client.Api.Versions(group, world), v => v.Progress == progress && v.Kind == kind);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Playing_before_placing_was_finished_is_not_forgotten(bool appIsBackDuringTheGame)
    {
        var cut = false;
        anna.OnFileStep = s => { if (s == "visible in the game folder" && !cut) { cut = true; throw new IOException("Power cut."); } };
        await Online();
        await anna.Ask(world, new Wish.Host());
        await Eventually(() => cut, "cut");
        await anna.StopApp();
        anna.Play.Start();
        if (appIsBackDuringTheGame) anna.StartApp();
        anna.Save(500, "an evening");
        anna.Play.Close();
        if (!appIsBackDuringTheGame) anna.StartApp();
        await IsHead(500, "an evening");
        await anna.Ask(world, new Wish.HandBack());
        await anna.Quiet(world);
    }

    [Fact]
    public async Task Known_world_is_never_shown_without_its_state_once_connected()
    {
        await anna.Host(world);
        for (var i = 0; i < 5; i++)
        {
            await anna.StopApp();
            anna.StartApp();
            var wrong = 0;
            anna.Client.Changed += s => { if (s.HasSnapshot && s.Worlds.GetValueOrDefault(world) is { World: null }) Interlocked.Increment(ref wrong); };
            await Online();
            Assert.Equal(0, wrong);
        }
    }

    [Fact]
    public async Task Hand_back_works_although_placing_fails()
    {
        anna.OnFileStep = s => { if (s == "copied into the game folder") throw new UnauthorizedAccessException("Denied."); };
        await Online();
        await anna.Ask(world, new Wish.Host());
        await anna.Until(world, Phase.Problem);
        await anna.Ask(world, new Wish.HandBack());
        await anna.Quiet(world);
        Assert.Null((await anna.Friend.Look(shared)).Hosting);
        Assert.Empty(Directory.EnumerateFileSystemEntries(anna.Saves));
    }

    [Fact]
    public async Task Another_Steam_account_on_the_same_PC_keeps_its_saves()
    {
        var bens = Path.Combine(anna.Game.SaveFolder(ben.Player), "valley.save");
        Shape.Write(bens, TestFolder.Save(100, "start"), anna.Player, DateTime.UtcNow, TimeSpan.Zero); // The same content as the shared world.
        await anna.Host(world);
        var session = (await anna.Friend.Look(shared)).Hosting!.SessionId;
        await anna.StopApp();
        using (var folder = new ClientFolder(anna.Data))
        await using (var client = new CrewClient(folder, new(new("http://localhost"), ben.Friend.Token, server.Server.CreateHandler()), ben.Player,
            anna.Clock, _ => anna.Play, _ => anna.Game, connector: ben.Connect, lookEvery: TimeSpan.FromMilliseconds(25)))
        {
            await Eventually(() => client.State.Worlds.GetValueOrDefault(world)?.World?.Hosting is not null, "online");
            Assert.False(client.State.Worlds[world].IsMine);
            await anna.Friend.HandBack(shared, session, shared.Head.Id);
            await Eventually(() => client.State.Worlds[world].World?.Hosting is null, "free");
            await Task.Delay(300);
            Assert.True(Shape.Exists(bens));
        }
        anna.StartApp(); // Anna's own notes are still there.
        await anna.Quiet(world);
    }

    [Fact]
    public async Task Wrong_answer_does_not_remove_the_newer_version()
    {
        await anna.Host(world);
        anna.Play.Start();
        anna.Save(300, "hours of work");
        await IsHead(300, "hours of work");
        anna.Save(50, "older");
        await anna.Until(world, Question.IsItTheSharedWorld);
        await anna.Ask(world, new Wish.ItIsTheSharedWorld());
        await IsHead(50, "older");
        await Has(300);
    }

    [Fact]
    public async Task Cut_off_save_of_an_unknown_format_is_not_uploaded_without_asking()
    {
        static byte[] New(byte[] save) { save[8] = 42; return save; }
        await anna.Host(world);
        anna.Play.Start();
        anna.Play.Save(anna.InGame(), New(TestFolder.Save(200, "good")));
        await Eventually(() => anna.Friend.Look(shared).Result.Head.Progress == 200, "good");
        anna.Play.Save(anna.InGame(), New(TestFolder.Save(300, new string('x', 1000))[..700]));
        anna.Play.Close();
        Assert.Contains("ends differently", (await anna.Until(world, Question.IsItTheSharedWorld)).Message?.ToString());
        await anna.Ask(world, new Wish.ItIsTheSharedWorld()); // Even then the good one stays.
        await Eventually(() => anna.Friend.Look(shared).Result.Head.Progress == 300, "accepted");
        await Has(200);
    }

    [Fact]
    public async Task Lost_copy_in_the_outbox_does_not_stop_later_saves()
    {
        await anna.Host(world);
        anna.Play.Start();
        anna.Cable.Fails = r => r.RequestUri!.AbsolutePath.EndsWith("/chunks/missing");
        anna.Save(200, "one");
        await Eventually(() => anna.Notes(world).Queue is [{ RequestId: not null }], "commit prepared");
        await anna.StopApp();
        File.Delete(Path.Combine(anna.WorldFolder(world), "outbox", anna.Notes(world).Queue[0].File));
        anna.Save(300, "two");
        anna.Cable.Fails = _ => false;
        anna.StartApp();
        await IsHead(300, "two");
        anna.Play.Close();
        await anna.Ask(world, new Wish.HandBack());
        await anna.Quiet(world);
    }

    [Fact]
    public async Task Files_held_by_a_virus_scanner_do_not_stop_the_app()
    {
        await anna.Host(world);
        await anna.StopApp();
        var left = Path.Combine(anna.WorldFolder(world), "outbox", "left.save");
        TestFolder.Write(left, [1]);
        var scanner = new FileStream(left, FileMode.Open, FileAccess.Read, FileShare.Read);
        var other = new FileStream(Path.Combine(anna.WorldFolder(world), "state.json"), FileMode.Open, FileAccess.Read, FileShare.None);
        anna.StartApp();
        await anna.Until(world, s => s.Message?.ToString().Contains("cannot be read") == true, "told");
        await other.DisposeAsync();
        await anna.Until(world, s => s.IsMine, "read again");
        anna.Play.Start();
        anna.Save(200, "played");
        await IsHead(200, "played");
        await scanner.DisposeAsync();
    }

    [Fact]
    public async Task Failed_copies_leave_nothing_behind()
    {
        if (!OperatingSystem.IsWindows()) return; // Elsewhere a lock does not stop reading.
        await anna.Host(world);
        anna.Play.Start();
        anna.Save(300, new string('y', 400_000));
        using (var other = new FileStream(Shape.FileIn(anna.InGame()), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        {
            other.Lock(300_000, 10);
            await Task.Delay(1000);
            Assert.True(Directory.GetFiles(Path.Combine(anna.WorldFolder(world), "outbox")).Length <= 1);
            other.Unlock(300_000, 10);
        }
        await IsHead(300, new string('y', 400_000));
    }

    [Fact]
    public async Task Without_access_the_player_can_stop_and_keep_the_save()
    {
        await ben.Host(world);
        ben.Play.Start();
        ben.Cable.Unplug();
        ben.Save(200, "ben");
        await Eventually(() => ben.Notes(world).Queue.Count == 1, "queued");
        await anna.Friend.Delete($"/v1/groups/{group}/members/{ben.Friend.SteamId}");
        ben.Play.Close();
        ben.Cable.Plug();
        await ben.Until(world, Question.StopFollowing);
        await ben.Ask(world, new Wish.StopFollowing());
        await Eventually(() => ben.Status(world) is null, "gone from the list");
        Assert.False(ben.Notes(world).IsActive);
        Assert.Equal(TestFolder.Save(200, "ben"), ben.Read());
    }

    [Fact]
    public async Task Playing_on_after_a_hand_back_that_never_arrived()
    {
        await anna.Host(world);
        anna.Cable.Fails = r => r.RequestUri!.AbsolutePath.EndsWith("/hand-back");
        await anna.Ask(world, new Wish.HandBack());
        await Eventually(() => anna.Notes(world).Pending is Request.Return, "pending");
        anna.Cable.Unplug();
        anna.Play.Start();
        anna.Save(500, "played on");
        await Eventually(() => anna.Notes(world).Queue.Count == 1, "queued");
        anna.Play.Close();
        anna.Cable.Fails = _ => false;
        anna.Cable.Plug();
        await IsHead(500, "played on");
        await anna.Quiet(world);
        Assert.Equal(Question.None, anna.Status(world)!.Question);
    }

    [Fact]
    public async Task Takeover_is_shown_during_the_game_when_uploads_wait_for_its_end()
    {
        anna.Folder.Settings = new(UploadOnlyAtEnd: true);
        await anna.Host(world);
        anna.Play.Start();
        anna.Save(200, "a");
        await Eventually(() => anna.Notes(world).Queue.Count == 1, "queued");
        anna.Cable.Unplug();
        server.Clock.Advance(TimeSpan.FromMinutes(5));
        var session = (await ben.Friend.Look(shared)).Hosting!.SessionId;
        await ben.Until(world, s => s.World?.Hosting is { Activity: HostActivity.Offline } && ben.Client.State.IsOnline, "offline");
        await ben.Ask(world, new Wish.TakeOver(session));
        await ben.Until(world, s => s.IsMine, "took over"); // Only possible while Anna is offline.
        anna.Cable.Plug();
        await anna.Until(world, s => !s.IsMine && s.Message?.ToString().Contains("no longer hosting") == true, "told");
        await Has(200, VersionKind.SideCopy);
    }

    /// <summary>Goes back to a backup of the server that only has the first version.</summary>
    async Task<TestServer> Restore(Crewtorch.Server.Data.WorldDoc backup)
    {
        await anna.StopApp();
        await server.Db.Worlds.ReplaceOneAsync(w => w.Id == world, backup);
        await server.Db.Versions.DeleteManyAsync(v => v.WorldId == world && v.Id != shared.Head.Id);
        var restored = new TestServer(Mongo.ConnectionString) { DatabaseName = server.DatabaseName };
        anna.Use(restored);
        return restored;
    }

    async Task<Crewtorch.Server.Data.WorldDoc> Backup() => await server.Db.Worlds.Find(w => w.Id == world).SingleAsync();

    async Task Play200()
    {
        anna.Play.Start();
        anna.Save(200, "after the backup");
        await IsHead(200, "after the backup");
        anna.Play.Close();
    }

    async Task OffersAndTakes200()
    {
        await anna.Until(world, Question.OfferLibraryCopy);
        Assert.NotNull(await anna.Client.Ask(world, new Wish.Host())); // It would replace the only copy.
        await anna.Ask(world, new Wish.UploadLibraryCopy());
        await anna.Until(world, Question.PushOrPull);
        await Has(200, VersionKind.SideCopy);
        await anna.StopApp();
    }

    [Fact]
    public async Task Server_restored_to_before_the_session()
    {
        var backup = await Backup();
        await anna.Host(world);
        await Play200();
        await using var restored = await Restore(backup);
        anna.StartApp();
        await OffersAndTakes200();
    }

    [Fact]
    public async Task Failed_look_at_the_history_is_repeated()
    {
        var backup = await Backup();
        await anna.Host(world);
        await Play200();
        await anna.Ask(world, new Wish.HandBack());
        await anna.Quiet(world);
        await using var restored = await Restore(backup);
        var failed = false;
        anna.Cable.Fails = r => !failed && r.RequestUri!.AbsolutePath.EndsWith("/versions") && (failed = true);
        anna.StartApp();
        await OffersAndTakes200();
        Assert.True(failed);
    }

    [Fact]
    public async Task Friend_played_on_the_restored_server_first()
    {
        var backup = await Backup();
        await anna.Host(world);
        await Play200();
        await anna.Ask(world, new Wish.HandBack());
        await anna.Quiet(world);
        await using var restored = await Restore(backup);
        restored.Clock.Advance(TimeSpan.FromHours(3));
        var friend = await restored.SignIn(TestServer.Ben);
        var session = await friend.Host(shared);
        var (version, chunks) = Friend.Save(Package(TestFolder.Save(120, "a few minutes")), shared.Head.Id);
        await friend.Upload(group, version, chunks);
        await friend.Post<Done>($"{Friend.Url(shared)}/runs", new CommitRunRequest(Guid.NewGuid(), session, version));
        await friend.HandBack(shared, session, version.Id);
        anna.StartApp();
        await OffersAndTakes200();
    }

    [Fact]
    public async Task Server_restored_to_a_backup_from_during_the_session()
    {
        await anna.Host(world);
        var backup = await Backup();
        await Play200();
        await anna.Until(world, Phase.Ready);
        await using var restored = await Restore(backup);
        anna.StartApp();
        await anna.Until(world, Question.PushOrPull);
        await Has(200, VersionKind.SideCopy);
        Assert.Null((await anna.Client.Api.Worlds(group)).Single().Hosting);
        await anna.Ask(world, new Wish.PushMine());
        await anna.Quiet(world);
        Assert.Equal(200, (await anna.Client.Api.Worlds(group)).Single().Head.Progress);
        await anna.StopApp();
    }

    [Fact]
    public async Task Version_the_player_gave_up_is_not_offered_again()
    {
        await Mismatch();
        anna.Play.Close();
        await anna.Ask(world, new Wish.PullTheirs());
        await Eventually(() => anna.Notes(world).Library is { IsGivenUp: true }, "moved out");
        var mine = anna.Notes(world).Library!.VersionId;
        await server.Db.Versions.DeleteManyAsync(v => v.Id == mine);
        await Task.Delay(300);
        Assert.Equal(Question.None, anna.Status(world)!.Question);
    }
}

public sealed class FolderRecoveryTests(Mongo mongo) : RecoveryTests(mongo) { private protected override Shape Shape => Shape.Folder; }

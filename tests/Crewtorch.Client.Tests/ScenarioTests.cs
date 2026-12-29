using System.Collections.Immutable;
using System.Text;
using Crewtorch.Client.Files;
using Crewtorch.Client.Worlds;
using Crewtorch.Core;
using Crewtorch.Protocol;
using Crewtorch.Server.Tests;
using MongoDB.Driver;

namespace Crewtorch.Client.Tests;

/// <summary>Two PCs, a fake game and the real server.</summary>
public abstract class ScenarioTests(Mongo mongo) : IClassFixture<Mongo>, IAsyncLifetime
{
    protected Mongo Mongo => mongo;
    private protected TestServer server = null!;
    private protected TestPc anna = null!, ben = null!;
    private protected Guid group, world;
    private protected World shared = null!;

    public async Task InitializeAsync()
    {
        server = new(mongo.ConnectionString);
        var (a, b, _, g) = await server.Friends();
        (group, anna, ben) = (g, new(server, a, Shape), new(server, b, Shape));
        // The first version comes from a private save that stays where it is.
        anna.Put(TestFolder.Save(100, "start"), "valley.save");
        shared = await anna.Client.AddWorld(group, "Our valley", anna.Game, anna.Game.FindSaves(anna.Player)!.Single(), _ => { }, default);
        world = shared.Id;
        anna.Delete("valley.save");
    }

    public async Task DisposeAsync()
    {
        await anna.DisposeAsync();
        await ben.DisposeAsync();
        await server.DisposeAsync();
    }

    /// <summary>What the game keeps a world in. All scenarios run with both.</summary>
    private protected virtual Shape Shape => Shape.File;
    private protected byte[] Package(byte[] content) => Shape.Package(content);
    private protected async Task<byte[]> Head() => Shape.Content(await anna.Friend.Download(group, (await anna.Friend.Look(shared)).Head));
    private protected async Task IsHead(uint tick, string body)
    {
        for (var i = 0; i < 500 && !(await Head()).SequenceEqual(TestFolder.Save(tick, body)); i++) await Task.Delay(10);
        Assert.Equal(Encoding.UTF8.GetString(TestFolder.Save(tick, body)), Encoding.UTF8.GetString(await Head()));
    }
    private protected static async Task Eventually(Func<bool> fits, string what)
    {
        for (var i = 0; i < 1000; i++, await Task.Delay(10)) if (fits()) return;
        throw new TimeoutException("Not reached: " + what);
    }

    /// <summary>Anna plays offline, Ben takes over and plays too, then Anna comes back.</summary>
    private protected async Task Mismatch()
    {
        await anna.Host(world);
        anna.Play.Start();
        await anna.Until(world, Phase.Playing);
        anna.Cable.Unplug();
        anna.Save(250, "anna offline");
        await anna.Until(world, s => s.HasUnsentSave, "unsent");
        server.Clock.Advance(TimeSpan.FromMinutes(5)); // The server believes only now that Anna is gone.
        var session = (await ben.Friend.Look(shared)).Hosting!.SessionId;
        await ben.Until(world, s => s.World?.Hosting is { Activity: HostActivity.Offline } && ben.Client.State.IsOnline, "sees that Anna is offline");
        await ben.Ask(world, new Wish.TakeOver(session));
        await ben.Until(world, Phase.Ready);
        ben.Play.Start();
        ben.Save(300, "ben");
        await IsHead(300, "ben");
        anna.Cable.Plug();
        await anna.Until(world, Question.PushOrPull);
        Assert.Equal(1, (await anna.Friend.History(shared)).Count(v => v.Kind == VersionKind.SideCopy));
        await IsHead(300, "ben");
    }
}

public class HostingTests(Mongo mongo) : ScenarioTests(mongo)
{
    [Fact]
    public async Task Friends_take_turns()
    {
        ben.Put(TestFolder.Save(5, "private"), "valley.save");
        await anna.Host(world);
        Assert.Contains("first Valley entry", anna.Status(world)!.Hint?.ToString());
        anna.Play.Start();
        await anna.Until(world, Phase.Playing);
        await ben.Until(world, s => s.World?.Hosting is { Activity: HostActivity.Playing, Players: 2 }, "sees Anna playing");
        Assert.Contains("hosting", await ben.Client.Ask(world, new Wish.Host()) is null
            ? (await ben.Until(world, s => s.Message is not null, "refused")).Message!.ToString() : "");
        anna.Save(200, "anna 1");
        await IsHead(200, "anna 1");
        anna.Save(300, "anna 2");
        await IsHead(300, "anna 2");
        anna.Play.Close();
        await anna.Ask(world, new Wish.HandBack());
        await anna.Quiet(world);
        Assert.Equal(2, (await anna.Friend.History(shared)).Count); // One run is one version.

        await ben.Until(world, s => s.World?.Hosting is null, "free");
        await ben.Ask(world, new Wish.Host());
        await ben.Until(world, Phase.Ready);
        Assert.Equal(TestFolder.Save(300, "anna 2"), ben.Read("valley.2.save"));
        ben.Play.Start();
        ben.Save(400, "ben", "valley.2.save");
        ben.Play.Close();
        await ben.Ask(world, new Wish.HandBack());
        await IsHead(400, "ben");
        await Eventually(() => !ben.Has("valley.2.save"), "moved out");
        Assert.Equal(TestFolder.Save(5, "private"), ben.Read("valley.save"));
    }

    [Fact]
    public async Task A_save_right_before_handing_back_is_uploaded_first()
    {
        await anna.Host(world);
        await Task.Delay(100); // The app has looked at the file and found it unchanged.
        anna.Put(TestFolder.Save(200, "last"));
        await anna.Ask(world, new Wish.HandBack());
        await IsHead(200, "last");
        await anna.Quiet(world);
        Assert.Equal(Question.None, anna.Status(world)!.Question);
    }

    [Fact]
    public async Task Nothing_is_placed_while_the_game_runs()
    {
        await anna.Until(world, s => s.World is not null, "online");
        anna.Play.Start();
        Assert.Contains("Close", (await anna.Client.Ask(world, new Wish.Host()))?.ToString());
        Assert.Empty(Directory.EnumerateFileSystemEntries(anna.Saves));
        anna.Play.Close();
        // The game is started between the click and the end of the download.
        anna.Cable.Fails = r => r.RequestUri!.AbsolutePath.Contains("/chunks/");
        await anna.Ask(world, new Wish.Host());
        await anna.Until(world, s => s.IsMine, "hosting");
        anna.Play.Start();
        anna.Cable.Fails = _ => false;
        await anna.Until(world, s => s.Message?.ToString().Contains("Close the game") == true, "asked to close the game");
        Assert.Empty(Directory.EnumerateFileSystemEntries(anna.Saves));
        anna.Play.Close();
        await anna.Until(world, Phase.Ready);
    }

    [Fact]
    public async Task Older_game_is_asked_about_first()
    {
        // The version was stored by a newer build than the one Anna has.
        var (version, chunks) = Friend.Save(Package(TestFolder.Save(500, "new build")), shared.Head.Id);
        await ben.Friend.Upload(group, version, chunks);
        var session = await ben.Friend.Host(shared);
        await ben.Friend.Post<Done>($"{Friend.Url(shared)}/runs", new CommitRunRequest(Guid.NewGuid(), session, version with { GameBuild = "101" }));
        await ben.Friend.HandBack(shared, session, version.Id);

        await anna.Until(world, s => s.World is { Hosting: null } w && w.Head.Id == version.Id, "sees it");
        await anna.Ask(world, new Wish.Host());
        await anna.Until(world, Question.PlaceInOlderGame);
        Assert.Empty(Directory.EnumerateFileSystemEntries(anna.Saves));
        await anna.Ask(world, new Wish.PlaceInOlderGame());
        await anna.Until(world, Phase.Ready);
    }

    [Theory]
    [InlineData("..\\..\\startup.bat")]
    [InlineData("flower_hill.save")]
    [InlineData("valley.exe")]
    public async Task Files_that_do_not_fit_are_refused(string name)
    {
        var (version, chunks) = Friend.Save(Package(TestFolder.Save(500)), shared.Head.Id);
        version = version with { Files = [version.Files[0] with { Path = name }] };
        await ben.Friend.Upload(group, version, chunks);
        var session = await ben.Friend.Host(shared);
        var answer = await ben.Friend.Send(HttpMethod.Post, $"{Friend.Url(shared)}/runs", new CommitRunRequest(Guid.NewGuid(), session, version));
        if (!answer.IsSuccessStatusCode) return; // The server did not even take it.
        await ben.Friend.HandBack(shared, session, version.Id);
        await anna.Until(world, s => s.World is { Hosting: null } w && w.Head.Id == version.Id, "sees it");
        await anna.Ask(world, new Wish.Host());
        Assert.Contains("Nothing was placed", (await anna.Until(world, Phase.Problem)).Message?.ToString());
        Assert.Empty(Directory.EnumerateFileSystemEntries(anna.Saves));
        await anna.Ask(world, new Wish.HandBack());
        await anna.Quiet(world);
    }

    [Fact]
    public async Task Upload_only_at_the_end()
    {
        anna.Folder.Settings = new(UploadOnlyAtEnd: true);
        await anna.Host(world);
        anna.Play.Start();
        foreach (uint tick in new uint[] { 200, 300, 400 })
        {
            anna.Save(tick, "save");
            await Task.Delay(200);
        }
        Assert.DoesNotContain(anna.Cable.Sent, s => s.EndsWith("/runs"));
        anna.Play.Close();
        await IsHead(400, "save");
        Assert.Single(anna.Cable.Sent, s => s.EndsWith("/runs"));
    }
}

public class ConnectionTests(Mongo mongo) : ScenarioTests(mongo)
{
    [Fact]
    public async Task An_hour_offline_and_a_restart_lose_nothing()
    {
        await anna.Host(world);
        anna.Play.Start();
        anna.Cable.Unplug();
        for (uint i = 1; i <= 12; i++)
        {
            anna.Save(200 + i, "offline " + i);
            await Task.Delay(120);
        }
        await anna.Until(world, s => s.HasUnsentSave, "waiting");
        anna.Play.Close();
        await anna.Ask(world, new Wish.HandBack());
        await anna.StopApp();
        Assert.True(anna.Has());
        anna.StartApp();
        await anna.Until(world, s => s.HasUnsentSave && s.IsMine, "remembers");
        Assert.NotNull((await ben.Friend.Look(shared)).Hosting);
        anna.Cable.Plug();
        await IsHead(212, "offline 12");
        await anna.Quiet(world);
        Assert.InRange((await anna.Friend.History(shared)).Count, 2, 3);
    }

    [Fact]
    public async Task Run_continues_after_the_app_restarts()
    {
        await anna.Host(world);
        anna.Play.Start();
        anna.Save(200, "before");
        await IsHead(200, "before");
        await anna.StopApp();
        anna.Save(300, "meanwhile");
        anna.StartApp();
        await IsHead(300, "meanwhile");
        Assert.Equal(2, (await anna.Friend.History(shared)).Count);
    }

    [Fact]
    public async Task Lost_answers_are_harmless()
    {
        var lost = new HashSet<string>();
        // Every kind of request works on the server, but its first answer never arrives.
        anna.Cable.LosesAnswer = r =>
        {
            var path = r.RequestUri!.AbsolutePath;
            lock (lost) return r.Method != HttpMethod.Get && lost.Add(path[(path.LastIndexOf('/') + 1)..]);
        };
        await anna.Until(world, s => s.World is not null && anna.Client.State.IsOnline, "online");
        await anna.Ask(world, new Wish.Host());
        await anna.Until(world, Phase.Ready);
        anna.Play.Start();
        anna.Save(200, "played");
        await IsHead(200, "played");
        anna.Play.Close();
        await anna.Ask(world, new Wish.HandBack());
        await anna.Quiet(world);
        Assert.Superset(new HashSet<string> { "host", "runs", "hand-back" }, lost);
        Assert.Equal(2, (await anna.Friend.History(shared)).Count);
    }

    [Fact]
    public async Task Player_without_access_keeps_the_save()
    {
        await ben.Host(world);
        ben.Play.Start();
        ben.Cable.Unplug();
        ben.Save(200, "ben");
        await ben.Until(world, s => s.HasUnsentSave, "unsent");
        await anna.Friend.Delete($"/v1/groups/{group}/members/{ben.Friend.SteamId}");
        ben.Play.Close();
        ben.Cable.Plug();
        Assert.Contains("kept on this PC", (await ben.Until(world, s => s.Message?.ToString().Contains("access") == true, "told")).Message?.ToString());
        Assert.Equal(TestFolder.Save(200, "ben"), ben.Read());
    }

    [Fact]
    public async Task Revoked_device_keeps_the_save_and_asks_to_sign_in()
    {
        await ben.Host(world);
        ben.Play.Start();
        await ben.Until(world, Phase.Playing);
        ben.Cable.Unplug();
        ben.Save(200, "ben");
        await ben.Until(world, s => s.HasUnsentSave, "unsent");
        var device = (await ben.Friend.Get<System.Collections.Immutable.ImmutableList<Device>>("/v1/devices")).Single();
        await ben.Friend.Delete($"/v1/devices/{device.Id}");
        ben.Cable.Plug();
        await Eventually(() => ben.Client.State.Problem?.ToString() == "Sign in again.", "asked to sign in");
        Assert.True(ben.Status(world)!.HasUnsentSave);
    }
}

public class ChoiceTests(Mongo mongo) : ScenarioTests(mongo)
{
    [Fact]
    public async Task Takeover_without_unsent_progress_moves_the_copy_out()
    {
        await anna.Host(world);
        await ben.Until(world, s => s.World?.Hosting?.Activity == HostActivity.Idle, "sees that Anna does nothing");
        await ben.Ask(world, new Wish.TakeOver(ben.Status(world)!.World!.Hosting!.SessionId));
        await ben.Until(world, Phase.Ready);
        var status = await anna.Quiet(world);
        Assert.Contains("Ben", status.Message?.ToString());
        Assert.Equal(Question.None, status.Question);
        Assert.Single(await anna.Friend.History(shared));
    }

    [Fact]
    public async Task Player_who_was_taken_over_can_push()
    {
        await Mismatch();
        // Anna has not noticed anything and plays on. That still belongs to the side copy.
        anna.Save(260, "anna still playing");
        await Eventually(() => anna.Friend.History(shared).Result.Any(v => v.Progress == 260), "stored");
        await anna.Until(world, s => !s.HasUnsentSave && s.Question == Question.PushOrPull, "still asked");
        Assert.Equal(1, (await anna.Friend.History(shared)).Count(v => v.Kind == VersionKind.SideCopy));
        Assert.Contains("Close", (await anna.Client.Ask(world, new Wish.PushMine()))?.ToString());
        anna.Play.Close();
        await Task.Delay(100);
        Assert.Contains("Ben is hosting", (await anna.Client.Ask(world, new Wish.PushMine()))?.ToString());
        Assert.True(anna.Has()); // Stays while the choice is open.

        ben.Play.Close();
        await ben.Ask(world, new Wish.HandBack());
        await ben.Quiet(world);
        await anna.Until(world, s => s.World?.Hosting is null, "free");
        await anna.Ask(world, new Wish.PushMine());
        await anna.Quiet(world);
        await IsHead(260, "anna still playing");
        var history = await anna.Friend.History(shared);
        Assert.Contains(history, v => v.Kind == VersionKind.SideCopy && v.Progress == 300);
    }

    [Fact]
    public async Task Player_who_was_taken_over_can_pull()
    {
        await Mismatch();
        anna.Play.Close();
        await anna.StopApp();
        anna.StartApp();
        await anna.Until(world, Question.PushOrPull);
        await Eventually(() => anna.Client.State.IsOnline && anna.Client.Ask(world, new Wish.PullTheirs()).Result is null, "pulled");
        await anna.Quiet(world);
        await IsHead(300, "ben");
        Assert.Contains(await anna.Friend.History(shared), v => v.Kind == VersionKind.SideCopy && v.Progress == 250);
    }

    [Fact]
    public async Task Another_world_in_the_slot_is_not_uploaded()
    {
        await anna.Host(world);
        anna.Play.Start();
        var private_ = TestFolder.Save(3, "my new world", mark: 99);
        anna.Play.Save(anna.InGame(), private_);
        var status = await anna.Until(world, Question.IsItTheSharedWorld);
        Assert.Contains("different save", status.Message?.ToString());
        await Task.Delay(200);
        await IsHead(100, "start");
        await anna.Ask(world, new Wish.ItIsAnotherWorld());
        anna.Play.Close();
        await anna.Until(world, Phase.Ready);
        Assert.Equal(private_, anna.Read());
        Assert.Equal(TestFolder.Save(100, "start"), anna.Read("valley.2.save"));
        await anna.Ask(world, new Wish.HandBack());
        await Eventually(() => !anna.Has("valley.2.save"), "moved out");
        Assert.Equal(private_, anna.Read());
    }

    [Fact]
    public async Task Half_a_save_never_replaces_a_good_one()
    {
        await anna.Host(world);
        anna.Play.Start();
        anna.Save(200, "good");
        await IsHead(200, "good");
        // The game crashes in the middle of its next save.
        var half = TestFolder.Save(300, new string('x', 1000))[..700];
        anna.Play.Save(anna.InGame(), half);
        anna.Play.Close();
        Assert.Contains("not complete", (await anna.Until(world, Question.ContinueWithLastSave)).Message?.ToString());
        Assert.Contains("not complete", (await anna.Client.Ask(world, new Wish.ItIsTheSharedWorld()))?.ToString());
        await IsHead(200, "good");
        await anna.Ask(world, new Wish.ItIsAnotherWorld());
        await anna.Until(world, Phase.Ready);
        Assert.Equal(TestFolder.Save(200, "good"), anna.Read("valley.2.save"));
        Assert.Equal(half, anna.Read());
    }

    [Fact]
    public async Task Question_disappears_when_the_save_is_completed()
    {
        await anna.Host(world);
        anna.Play.Start();
        anna.Play.Save(anna.InGame(), TestFolder.Save(300, "slow disk")[..60]);
        await anna.Until(world, Question.ContinueWithLastSave);
        anna.Save(300, "slow disk");
        await IsHead(300, "slow disk");
        await anna.Until(world, s => s.Question == Question.None, "no question");
    }

    [Fact]
    public async Task Older_progress_needs_a_confirmation()
    {
        await anna.Host(world);
        anna.Play.Start();
        anna.Save(50, "loaded an older backup");
        Assert.Contains("older", (await anna.Until(world, Question.IsItTheSharedWorld)).Message?.ToString());
        await anna.Ask(world, new Wish.ItIsTheSharedWorld());
        await IsHead(50, "loaded an older backup");
    }

    [Fact]
    public async Task Restored_server_is_offered_the_newer_save()
    {
        var before = await server.Db.Worlds.Find(w => w.Id == world).SingleAsync();
        await anna.Host(world);
        anna.Play.Start();
        anna.Save(200, "after the backup");
        await IsHead(200, "after the backup");
        anna.Play.Close();
        await anna.Ask(world, new Wish.HandBack());
        await anna.Quiet(world);
        await anna.StopApp();
        await server.Db.Worlds.ReplaceOneAsync(w => w.Id == world, before);
        await server.Db.Versions.DeleteManyAsync(v => v.WorldId == world && v.Id != shared.Head.Id);
        await using var restored = new TestServer(Mongo.ConnectionString) { DatabaseName = server.DatabaseName };
        anna.Use(restored);

        anna.StartApp();
        await anna.Until(world, Question.OfferLibraryCopy);
        await anna.Ask(world, new Wish.UploadLibraryCopy());
        await anna.Until(world, Question.PushOrPull);
        await anna.Ask(world, new Wish.PushMine());
        await anna.Quiet(world);
        var head = (await anna.Client.Api.Worlds(group)).Single().Head;
        Assert.Equal(200, head.Progress);
        await anna.StopApp();
    }

    [Fact]
    public async Task Save_brought_back_by_Steam_Cloud_is_left_alone()
    {
        await anna.Host(world);
        await anna.Ask(world, new Wish.HandBack());
        await anna.Quiet(world);
        anna.Put(TestFolder.Save(100, "start"));
        Assert.Contains("old copy", (await anna.Until(world, s => s.Message is not null, "warned")).Message?.ToString());
        await anna.Host(world);
        Assert.Equal(["valley.2.save", "valley.save"], Directory.EnumerateFileSystemEntries(anna.Saves).Select(Path.GetFileName).Order());
        await anna.Ask(world, new Wish.HandBack());
        await Eventually(() => !anna.Has("valley.2.save"), "moved out");
        Assert.True(anna.Has());
    }
}

public class InterruptionTests(Mongo mongo) : ScenarioTests(mongo)
{
    [Theory]
    [InlineData("copied into the game folder")]
    [InlineData("visible in the game folder")]
    [InlineData("source removed")]
    [InlineData("copied into the library")]
    [InlineData("complete in the library")]
    [InlineData("removed from the game folder")]
    public async Task Interrupted_file_steps_are_finished(string where)
    {
        var cut = false;
        anna.OnFileStep = step => { if (step == where && !cut) { cut = true; throw new IOException("The power is gone."); } };
        await anna.Until(world, s => s.World is not null && anna.Client.State.IsOnline, "online");
        await anna.Ask(world, new Wish.Host());
        if (where.Contains("game folder") && !where.StartsWith("removed") || where == "source removed")
        {
            await Eventually(() => cut, "interrupted");
            await anna.StopApp();
            anna.StartApp();
        }
        await anna.Until(world, Phase.Ready);
        await anna.Ask(world, new Wish.HandBack());
        await Eventually(() => cut, "interrupted");
        await anna.StopApp();
        anna.StartApp();
        await anna.Quiet(world);
        Assert.Empty(Directory.EnumerateFileSystemEntries(anna.Saves));
        Assert.Equal(TestFolder.Save(100, "start"), Shape.Content(File.ReadAllBytes(Path.Combine(anna.WorldFolder(world), "library.save"))));
    }

    [Fact]
    public async Task Damaged_notes_are_not_replaced()
    {
        await anna.Host(world);
        await anna.StopApp();
        var notes = Path.Combine(anna.WorldFolder(world), "state.json");
        foreach (var file in new[] { notes, notes + ".bak" }) File.WriteAllText(file, "{");
        anna.StartApp();
        Assert.Contains("damaged", (await anna.Until(world, Phase.Problem)).Message?.ToString());
        Assert.NotNull(await anna.Client.Ask(world, new Wish.Host()));
        Assert.Equal("{", File.ReadAllText(notes));
        Assert.True(anna.Has());
    }
}

public sealed class FolderHostingTests(Mongo mongo) : HostingTests(mongo)
{
    private protected override Shape Shape => Shape.Folder;

    [Fact]
    public async Task Crash_between_two_files_does_not_replace_the_last_good_save()
    {
        await anna.Host(world);
        anna.Play.Start();
        anna.Save(200, "good");
        await IsHead(200, "good");
        var good = (await anna.Friend.Look(shared)).Head;

        // Every file is complete, so nobody can see that they do not belong together.
        File.WriteAllText(Path.Combine(anna.InGame(), "Things", "0.json"), """{ "from": "the next save" }""");
        anna.Play.Close();
        for (var i = 0; (await anna.Friend.Look(shared)).Head.Id == good.Id; i++)
        {
            Assert.True(i < 200);
            await Task.Delay(50);
        }
        Assert.Contains(await anna.Friend.Get<ImmutableList<Protocol.Version>>($"/v1/groups/{group}/worlds/{world}/versions"), v => v.Id == good.Id);
    }

    [Fact]
    public async Task Everybody_keeps_their_character_when_the_host_changes()
    {
        string Character(TestPc pc, string player) => Path.Combine(pc.InGame(), "Players", "Player_" + player);
        void Earn(TestPc pc, string player, string money)
        {
            Directory.CreateDirectory(Character(pc, player));
            File.WriteAllText(Path.Combine(Character(pc, player), "Money.json"), money);
        }
        string Money(TestPc pc, string player) => File.ReadAllText(Path.Combine(Character(pc, player), "Money.json"));
        async Task Play(TestPc pc, uint tick, Action more)
        {
            await pc.Host(world);
            pc.Play.Start();
            more();
            pc.Save(tick, "played");
            pc.Play.Close();
            await IsHead(tick, "played");
            await pc.Ask(world, new Wish.HandBack());
            await pc.Quiet(world);
        }

        var (a, b) = (anna.Friend.SteamId, ben.Friend.SteamId);
        await Play(anna, 200, () => { Earn(anna, "0", "11"); Earn(anna, b, "22"); });
        await ben.Until(world, s => s.World is { Hosting: null, Head.Progress: 200 }, "sees it");
        await Play(ben, 300, () =>
        {
            Assert.Equal(("22", "11"), (Money(ben, "0"), Money(ben, a)));
            Assert.False(Directory.Exists(Character(ben, b)));
            Earn(ben, "0", "23");
        });
        await anna.Until(world, s => s.World is { Hosting: null, Head.Progress: 300 }, "sees it");
        await Play(anna, 400, () => Assert.Equal(("11", "23"), (Money(anna, "0"), Money(anna, b))));
    }
}
public sealed class FolderConnectionTests(Mongo mongo) : ConnectionTests(mongo) { private protected override Shape Shape => Shape.Folder; }
public sealed class FolderChoiceTests(Mongo mongo) : ChoiceTests(mongo) { private protected override Shape Shape => Shape.Folder; }
public sealed class FolderInterruptionTests(Mongo mongo) : InterruptionTests(mongo) { private protected override Shape Shape => Shape.Folder; }

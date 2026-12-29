using Crewtorch.Client.Files;
using Crewtorch.Client.Worlds;
using Crewtorch.Games;
using Microsoft.Extensions.Time.Testing;

namespace Crewtorch.Client.Tests;

public sealed class FileTests : IDisposable
{
    sealed class PowerCut : Exception;

    readonly TestFolder pc = new();

    public void Dispose() => pc.Dispose();

    JsonFile<Notes> NotesFile() => new(Path.Combine(pc.Root, "world", "state.json"), NotesJson.Default.Notes);

    [Fact]
    public void Notes_survive_and_damage_is_noticed()
    {
        var file = NotesFile();
        Assert.Null(file.Read());
        var notes = new Notes(Guid.NewGuid(), Guid.NewGuid(), "dirt-town")
        {
            Pending = new Request.Take(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UnixEpoch),
            Placed = new("valley.save", "hash", new(5, DateTimeOffset.UnixEpoch), new("valley", "Valley", "07", 9)),
            Queue = [new(Guid.NewGuid(), Guid.NewGuid(), "a.save", "h", new("valley", "Valley", "07", 10), "1", DateTimeOffset.UnixEpoch)],
            Step = FileStep.MovingOut,
        };
        file.Write(notes);
        var read = file.Read()!;
        Assert.Equal(notes.Queue, read.Queue);
        Assert.Equal(notes with { Queue = [] }, read with { Queue = [] });

        file.Write(notes with { HandBack = true });
        File.WriteAllText(file.Path, "{ half of i");
        Assert.False(file.Read()!.HandBack); // The backup is one step older. Every step can be repeated.
        File.WriteAllText(file.Path + ".bak", "");
        Assert.Throws<InvalidDataException>(() => file.Read());
    }

    [Fact]
    public void Placing_and_moving_out_leave_private_saves_alone()
    {
        var mine = TestFolder.Write(pc.InGame("valley.save"), TestFolder.Save(5, "private"));
        var shared = TestFolder.Write(pc.InLibrary("incoming.save"), TestFolder.Save(9, "shared"));
        var files = new SaveFiles();
        files.Place(pc.InLibrary("incoming.save"), pc.InGame("valley.2.save"), shared);
        Assert.False(File.Exists(pc.InLibrary("incoming.save")));
        files.MoveOut(pc.InGame("valley.2.save"), pc.InLibrary("library.save"), shared);
        Assert.Equal(mine, SaveFiles.Hash(pc.InGame("valley.save")));
        Assert.Equal(shared, SaveFiles.Hash(pc.InLibrary("library.save")));
        Assert.Single(Directory.EnumerateFiles(pc.Saves));
    }

    [Fact]
    public void Foreign_file_with_the_same_name_is_never_replaced_or_moved()
    {
        var foreign = TestFolder.Write(pc.InGame("valley.save"), TestFolder.Save(5, "private"));
        var shared = TestFolder.Write(pc.InLibrary("incoming.save"), TestFolder.Save(9, "shared"));
        var files = new SaveFiles();
        Assert.Throws<UnexpectedFileException>(() => files.Place(pc.InLibrary("incoming.save"), pc.InGame("valley.save"), shared));
        Assert.Throws<UnexpectedFileException>(() => files.MoveOut(pc.InGame("valley.save"), pc.InLibrary("library.save"), shared));
        Assert.Equal(foreign, SaveFiles.Hash(pc.InGame("valley.save")));
        Assert.True(File.Exists(pc.InLibrary("incoming.save")));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Placing_can_be_continued_after_every_step(int stopAfter)
    {
        var (source, target) = (pc.InLibrary("incoming.save"), pc.InGame("valley.save"));
        var hash = TestFolder.Write(source, TestFolder.Save(9));
        var steps = 0;
        var interrupted = new SaveFiles(_ => { if (++steps == stopAfter) throw new PowerCut(); });
        Assert.Throws<PowerCut>(() => interrupted.Place(source, target, hash));
        Assert.True(SaveFiles.Has(source, hash) || SaveFiles.Has(target, hash));
        new SaveFiles().Place(source, target, hash);
        Assert.Equal([target], Directory.EnumerateFiles(pc.Saves));
        Assert.True(SaveFiles.Has(target, hash));
        Assert.False(File.Exists(source));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Moving_out_can_be_continued_after_every_step(int stopAfter)
    {
        var (source, target) = (pc.InGame("valley.save"), pc.InLibrary("library.save"));
        TestFolder.Write(target, TestFolder.Save(1, "from last time"));
        var hash = TestFolder.Write(source, TestFolder.Save(9));
        var steps = 0;
        var interrupted = new SaveFiles(_ => { if (++steps == stopAfter) throw new PowerCut(); });
        Assert.Throws<PowerCut>(() => interrupted.MoveOut(source, target, hash));
        Assert.True(SaveFiles.Has(source, hash) || SaveFiles.Has(target, hash));
        new SaveFiles().MoveOut(source, target, hash);
        Assert.Empty(Directory.EnumerateFiles(pc.Saves));
        Assert.True(SaveFiles.Has(target, hash));
    }

    [Fact]
    public void Incomplete_source_never_appears_in_the_game_folder()
    {
        TestFolder.Write(pc.InLibrary("incoming.save"), TestFolder.Save(9)[..20]);
        Assert.Throws<UnexpectedFileException>(() =>
            new SaveFiles().Place(pc.InLibrary("incoming.save"), pc.InGame("valley.save"), new string('a', 64)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(pc.Saves));
    }

    [Fact]
    public void Links_are_refused()
    {
        var elsewhere = Path.Combine(pc.Root, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        var link = Path.Combine(pc.Root, "link");
        if (OperatingSystem.IsWindows())
        {
            // A junction needs no special rights, unlike a symbolic link.
            var start = new System.Diagnostics.ProcessStartInfo("cmd", ["/c", "mklink", "/J", link, elsewhere]) { RedirectStandardOutput = true, CreateNoWindow = true };
            using var process = System.Diagnostics.Process.Start(start)!;
            process.WaitForExit();
        }
        else Directory.CreateSymbolicLink(link, elsewhere);
        Assert.True(Directory.Exists(link));
        var hash = TestFolder.Write(pc.InLibrary("incoming.save"), TestFolder.Save(9));
        Assert.Throws<UnexpectedFileException>(() => new SaveFiles().Place(pc.InLibrary("incoming.save"), Path.Combine(link, "valley.save"), hash));
        Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere));
        Directory.Delete(link);
    }
}

public sealed class FollowerTests : IDisposable
{
    readonly TestFolder pc = new();
    readonly FakeTimeProvider clock = new(DateTimeOffset.UtcNow);
    readonly string path;
    readonly SaveFollower follower;
    Placed known;
    Stamp? accepted;
    int copies;

    public FollowerTests()
    {
        path = pc.InGame("valley.save");
        var hash = TestFolder.Write(path, TestFolder.Save(100));
        known = new("valley.save", hash, Stamp.Of(path)!, pc.Game.Read(path)!);
        follower = new(path, pc.Game.Rules, GameSaves.Of(pc.Game, TestFolder.Player, new()), clock);
    }

    public void Dispose() => pc.Dispose();

    Sighting Look(double secondsLater = 0)
    {
        clock.Advance(TimeSpan.FromSeconds(secondsLater));
        return follower.Look(known.Stamp, known.Hash, known.Info, accepted, () => pc.InLibrary($"copy{copies++}.save"));
    }

    [Fact]
    public void Nothing_happens_while_nothing_changes()
    {
        for (var i = 0; i < 5; i++) Assert.IsType<Sighting.Known>(Look(5));
        Assert.Equal(0, copies);
    }

    [Fact]
    public void Slow_save_is_taken_only_when_it_is_complete()
    {
        var save = TestFolder.Save(200, new string('x', 5000));
        using (var game = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
        {
            foreach (var part in save.Chunk(1000))
            {
                game.Write(part);
                game.Flush();
                Assert.IsType<Sighting.Busy>(Look(1.5));
            }
        }
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(1));
        Assert.IsType<Sighting.Busy>(Look(1));
        Assert.IsType<Sighting.Busy>(Look(1));
        var finished = Assert.IsType<Sighting.Finished>(Look(1));
        Assert.Equal(save, File.ReadAllBytes(finished.Copy));
        Assert.Equal(200, finished.Info.Progress);
    }

    [Fact]
    public void Copy_is_thrown_away_when_the_file_changes_meanwhile()
    {
        TestFolder.Write(path, TestFolder.Save(200));
        Look();
        clock.Advance(TimeSpan.FromSeconds(3));
        // The game writes in the moment between choosing the name of the copy and the end of copying.
        using var slow = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        var target = pc.InLibrary("copy.save");
        var sighting = follower.Look(known.Stamp, known.Hash, known.Info, null, () =>
        {
            slow.SetLength(20);
            return target;
        });
        // The size differs from the one the follower had seen, so either it is thrown away or it is not a valid save.
        Assert.IsNotType<Sighting.Finished>(sighting);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void Game_can_write_set_aside_and_delete_the_file_while_it_is_read()
    {
        // Dirt Town moves the old save into its backup folder and then writes a new one.
        using var reading = SaveFiles.OpenShared(path);
        reading.ReadByte();
        File.Move(path, pc.InGame("backup.tmp"));
        File.WriteAllBytes(path, TestFolder.Save(300));
        using var again = SaveFiles.OpenShared(path);
        again.ReadByte();
        File.WriteAllBytes(path, TestFolder.Save(301));
        File.Delete(path);
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData(200, "flower_hill", 7, "different save")]
    [InlineData(200, "valley", 8, "different save")]
    [InlineData(50, "valley", 7, "older")]
    public void Another_world_in_the_slot_is_doubtful(uint tick, string site, ulong mark, string reason)
    {
        TestFolder.Write(path, TestFolder.Save(tick, "other", site, mark));
        Look();
        var doubt = Assert.IsType<Sighting.Doubtful>(Look(3));
        Assert.Contains(reason, doubt.Reason);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(pc.Root, "library")));

        accepted = doubt.Stamp;
        Assert.IsType<Sighting.Finished>(Look(1));
    }

    [Fact]
    public void Damaged_and_missing_files_are_doubtful()
    {
        File.WriteAllText(path, "this is not a save, but it is long enough to be one");
        Look();
        Assert.Contains("not complete", Assert.IsType<Sighting.Doubtful>(Look(3)).Reason);
        File.Delete(path);
        Look();
        Assert.IsType<Sighting.Busy>(Look(5)); // The game may just be replacing it.
        Assert.Null(Assert.IsType<Sighting.Doubtful>(Look(6)).Stamp);
    }

    [Fact]
    public void Same_content_saved_again_needs_no_copy()
    {
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        Look();
        var finished = Assert.IsType<Sighting.Finished>(Look(3));
        Assert.Equal((known.Hash, ""), (finished.Hash, finished.Copy));
    }
}

/// <summary>The same promises for games that keep a world in a folder.</summary>
public sealed class FolderFileTests : IDisposable
{
    sealed class PowerCut : Exception;

    readonly string root = Directory.CreateTempSubdirectory("crewtorch-folders-").FullName;
    readonly FakeTimeProvider clock = new(DateTimeOffset.UtcNow);
    readonly Game game;
    readonly string saves, path;
    int copies;

    public FolderFileTests()
    {
        game = FolderTown.Game.In(root);
        saves = game.SaveFolder(TestFolder.Player);
        path = Path.Combine(saves, "valley.save");
    }

    public void Dispose() => Directory.Delete(root, true);

    string Library(string name) => Path.Combine(root, "library", name);
    GameSaves Saves(Action<string>? step = null) => GameSaves.Of(game, TestFolder.Player, new(step));
    void Write(uint tick, string body = "ground") => Shape.Folder.Write(path, TestFolder.Save(tick, body), TestFolder.Player, clock.GetUtcNow().UtcDateTime, TimeSpan.Zero);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Placing_can_be_continued_after_every_step(int stopAfter)
    {
        var hash = TestFolder.Write(Library("incoming.save"), Shape.Folder.Package(TestFolder.Save(9)));
        Directory.CreateDirectory(saves);
        var steps = 0;
        Assert.Throws<PowerCut>(() => Saves(_ => { if (++steps == stopAfter) throw new PowerCut(); }).Place(Library("incoming.save"), path, hash));
        Assert.True(!Directory.Exists(path) || Saves().Has(path, hash)); // The game sees all of it or nothing.
        Assert.True(SaveFiles.Has(Library("incoming.save"), hash) || Saves().Has(path, hash));
        Saves().Place(Library("incoming.save"), path, hash);
        Assert.Equal([path], Directory.EnumerateFileSystemEntries(saves));
        Assert.True(Saves().Has(path, hash));
        Assert.False(File.Exists(Library("incoming.save")));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Moving_out_can_be_continued_after_every_step(int stopAfter)
    {
        Write(9);
        var hash = Saves().CopyUnchanged(path, Library("other"))!;
        var steps = 0;
        Assert.Throws<PowerCut>(() => Saves(_ => { if (++steps == stopAfter) throw new PowerCut(); }).MoveOut(path, Library("library.save"), hash));
        Assert.True(Saves().Has(path, hash) || SaveFiles.Has(Library("library.save"), hash));
        Assert.True(!Directory.Exists(path) || Saves().Has(path, hash));
        Saves().MoveOut(path, Library("library.save"), hash);
        Assert.Empty(Directory.EnumerateFileSystemEntries(saves));
        Assert.True(SaveFiles.Has(Library("library.save"), hash));
    }

    [Fact]
    public void Leftovers_that_cannot_be_deleted_do_not_stop_anything()
    {
        Write(9);
        var things = Path.Combine(path, "Things", "0.json");
        File.SetAttributes(things, FileAttributes.ReadOnly);
        var hash = Saves().CopyUnchanged(path, Library("other"))!;
        Saves().MoveOut(path, Library("library.save"), hash);
        Assert.Empty(Directory.EnumerateFileSystemEntries(saves));

        // A leftover from an earlier time goes away with the next step.
        Directory.CreateDirectory(Path.Combine(saves, "~crewtorch-old-1.tmp", "Inside"));
        Saves().Place(Library("library.save"), path, hash);
        Assert.Equal([path], Directory.EnumerateFileSystemEntries(saves));
    }

    [Fact]
    public void Folder_that_is_not_ours_is_never_replaced_or_moved()
    {
        Write(5, "private");
        var hash = TestFolder.Write(Library("incoming.save"), Shape.Folder.Package(TestFolder.Save(9)));
        Assert.Throws<UnexpectedFileException>(() => Saves().Place(Library("incoming.save"), path, hash));
        Assert.Throws<UnexpectedFileException>(() => Saves().MoveOut(path, Library("library.save"), hash));
        Assert.Equal(TestFolder.Save(5, "private"), File.ReadAllBytes(Shape.Folder.FileIn(path)));
        Assert.Equal([path], Directory.EnumerateFileSystemEntries(saves));
    }

    [Fact]
    public void Damaged_package_never_appears()
    {
        Directory.CreateDirectory(saves);
        var package = Shape.Folder.Package(TestFolder.Save(9));
        var hash = TestFolder.Write(Library("whole"), package);
        TestFolder.Write(Library("incoming.save"), package[..(package.Length / 2)]);
        Assert.Throws<UnexpectedFileException>(() => Saves().Place(Library("incoming.save"), path, hash));
        Assert.Empty(Directory.EnumerateFileSystemEntries(saves));
    }

    [Fact]
    public void Only_finished_folders_with_a_real_change_are_reported()
    {
        Write(100);
        var saved = Saves();
        var hash = saved.CopyUnchanged(path, Library("first"))!;
        var (stamp, info) = (saved.StampOf(path)!, game.Read(path)!);
        var follower = new SaveFollower(path, game.Rules, saved, clock);
        Sighting Look(double later)
        {
            clock.Advance(TimeSpan.FromSeconds(later));
            return follower.Look(stamp, hash, info, null, () => Library($"copy{copies++}"));
        }

        Assert.IsType<Sighting.Known>(Look(10));

        // The game writes one file after another.
        for (var i = 0; i < 4; i++)
        {
            File.WriteAllText(Path.Combine(path, "Things", $"{i}.json"), $$"""{ "new": {{i}} }""");
            Assert.IsType<Sighting.Busy>(Look(2));
        }
        Assert.IsType<Sighting.Busy>(Look(2));
        var finished = Assert.IsType<Sighting.Finished>(Look(2));
        Assert.True(File.Exists(finished.Copy));
        (stamp, hash) = (finished.Stamp, finished.Hash);
        Assert.IsType<Sighting.Known>(Look(1));

        // Exactly the same again.
        File.WriteAllText(Path.Combine(path, "Things", "0.json"), """{ "new": 0 }""");
        File.SetLastWriteTimeUtc(Path.Combine(path, "Things", "0.json"), clock.GetUtcNow().UtcDateTime.AddMinutes(1));
        Look(1);
        Assert.Equal("", Assert.IsType<Sighting.Finished>(Look(4)).Copy);
        stamp = saved.StampOf(path)!;

        // It crashes in the middle of a file.
        File.WriteAllText(Path.Combine(path, "Things", "1.json"), """{ "new": """);
        Look(1);
        Assert.True(Assert.IsType<Sighting.Doubtful>(Look(4)).IsIncomplete);

        Directory.Delete(path, true);
        Look(1);
        Assert.IsType<Sighting.Busy>(Look(5));
        Assert.Null(Assert.IsType<Sighting.Doubtful>(Look(6)).Stamp);
    }
}

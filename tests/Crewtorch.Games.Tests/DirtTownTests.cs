using System.Buffers.Binary;
using System.Text;
using Crewtorch.Core;

namespace Crewtorch.Games.Tests;

public sealed class DirtTownTests : IDisposable
{
    static readonly SteamId Player = new(76561198000000001), Other = new(76561198000000002);
    readonly string root = Directory.CreateTempSubdirectory("crewtorch-games-").FullName;
    readonly Game game;

    public DirtTownTests() => game = Game.Find("dirt-town")!.In(root);

    public void Dispose() => Directory.Delete(root, true);

    static byte[] Save(string site = "sites/valley/valley.toml", uint tick = 1000, ulong stamp = 7, string body = "ground")
    {
        var path = Encoding.UTF8.GetBytes(site);
        var head = new byte[24 + path.Length + 4];
        "DIGSAVEG"u8.CopyTo(head);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(8), 41);
        BinaryPrimitives.WriteUInt64LittleEndian(head.AsSpan(12), stamp);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(20), (uint)path.Length);
        path.CopyTo(head, 24);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(24 + path.Length), tick);
        return [.. head, .. Encoding.UTF8.GetBytes(body), 0, 0, 0, 0, 2, 0, 0, 0, 5, .. "dozer"u8, 5, .. "truck"u8];
    }

    SaveInfo? Read(byte[] save) => game.Rules.Read(new MemoryStream(save));

    void Write(SteamId player, string name, byte[] content)
    {
        Directory.CreateDirectory(game.SaveFolder(player));
        File.WriteAllBytes(Path.Combine(game.SaveFolder(player), name), content);
    }

    [Fact]
    public void Only_saves_of_the_signed_in_account_are_listed()
    {
        Write(Player, "valley.save", Save());
        Write(Player, "flower_hill.2.save", Save("sites/flower_hill/flower_hill.toml"));
        Write(Player, "foreign.save", "something else entirely, and long enough"u8.ToArray());
        Write(Player, "valley.jpg", [1]);
        Write(Other, "quarry.save", Save());
        Assert.EndsWith(Path.Combine("Dirt Town", "39734273", "saves"), game.SaveFolder(Player));
        Assert.Equal([("flower_hill.2.save", "Flower Hill"), ("valley.save", "Valley")],
            game.FindSaves(Player)!.Select(s => (s.FileName, s.Info.Title)));
    }

    [Fact]
    public void Missing_game_is_reported_and_nothing_is_created()
    {
        Assert.Null(game.FindSaves(Player));
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
    }

    [Fact]
    public void Header_is_read() =>
        Assert.Equal(new SaveInfo("valley", "Valley", "0700000000000000", 1000), Read(Save()));

    [Fact]
    public void Cut_off_and_foreign_files_are_not_saves()
    {
        var save = Save(body: "");
        for (var length = 0; length < save.Length; length++) Assert.Null(Read(save[..length]));
        Assert.NotNull(Read(save));
        Assert.NotNull(Read([.. save[..8], 42, .. save[9..^3]])); // A later version may end in another way.
        Assert.Null(Read([.. "DIGSAVEX"u8, .. Save()[8..]]));
        Assert.Null(Read(Save("sites/../../evil/..toml")));
        Assert.Null(Read(Save("sites/a b/a:b.toml")));
        var huge = Save();
        BinaryPrimitives.WriteUInt32LittleEndian(huge.AsSpan(20), uint.MaxValue);
        Assert.Null(Read(huge));
    }

    [Theory]
    [InlineData("valley.save", "")]
    [InlineData("valley.2.save", "valley.save,valley.3.save")]
    [InlineData("valley.4.save", "VALLEY.SAVE,valley.2.save,valley.3.save,flower_hill.save")]
    public void Free_slot_is_the_next_one_the_game_would_use(string expected, string existing) =>
        Assert.Equal(expected, game.Rules.FreeSlot(Read(Save())!, existing.Split(',')));

    [Fact]
    public void Same_world_means_same_site_and_ground_and_no_step_back()
    {
        var known = Read(Save())!;
        Assert.True(game.Rules.IsSameWorld(known, known));
        Assert.True(game.Rules.IsSameWorld(known, Read(Save(tick: 1001))!));
        Assert.False(game.Rules.IsSameWorld(known, Read(Save(tick: 999))!));
        Assert.False(game.Rules.IsSameWorld(known, Read(Save(tick: 2000, stamp: 8))!));
        Assert.False(game.Rules.IsSameWorld(known, Read(Save("sites/flower_hill/flower_hill.toml", 2000))!));
    }

    [Theory]
    [InlineData("valley.save", true)]
    [InlineData("valley.12.save", true)]
    [InlineData("valley.1.save", false)]
    [InlineData("valley.02.save", false)]
    [InlineData("..\\valley.save", false)]
    [InlineData("valley.save.bat", false)]
    [InlineData("valley.save\n", false)]
    public void Only_names_of_the_game_are_accepted(string name, bool accepted) => Assert.Equal(accepted, game.Rules.IsSaveFileName(name));

    [Fact]
    public void Sixty_ticks_are_one_second() => Assert.Equal(TimeSpan.FromHours(2), game.Rules.Played(2 * 60 * 60 * 60));

    [Fact]
    public void Player_is_told_which_entry_to_load()
    {
        var info = Read(Save())!;
        Assert.Contains("first Valley entry", game.Rules.HowToLoad("valley.save", info, DateTimeOffset.Now).ToString());
        Assert.Contains("Valley entry number 2", game.Rules.HowToLoad("valley.2.save", info, DateTimeOffset.Now).ToString());
    }

    [Fact]
    public void Log_tells_players_and_saves()
    {
        // Recorded from a real session. Names, IDs and folders are replaced.
        const string log = """
            steam: up, app 5275590, account 1, build 27535554, branch public, deck 0, owned 1, shared 0
            main menu
            net: hosting on Steam as 76561198000000001
            save: loaded at tick 640624, 29 of 29 record(s) on 27 machine(s), in a seat, from C:\Users\X\AppData\Roaming\Dirt Town\1/saves/valley.save
            net: player -1 left
            net: player 1 greeted with the paint, 16 byte(s), 0 painted cell(s) and 0 piece(s)
            net: player 1 joined, drives nothing
            net: player 1 takes hauler
            net: player 2 joined, drives nothing
            save: set C:\Users\X\AppData\Roaming\Dirt Town\1/saves/valley.save aside as C:\Users\X\AppData\Roaming\Dirt Town\1/backup\valley-20261228-204351.save
            save: wrote C:\Users\X\AppData\Roaming\Dirt Town\1/saves/valley.save at tick 658624, 29 machine(s), 18.15 MB of which 18.10 MB is ground
            net: player 1 leaves
            net: player 1 left
            net: left the session, 0.00 s to send what was queued
            """;
        var reader = game.Rules.CreateLog();
        var now = DateTimeOffset.UnixEpoch;
        var players = new List<int?>();
        var saves = 0;
        foreach (var line in log.Split('\n'))
        {
            if (reader.Read(line.TrimEnd('\r'), now += TimeSpan.FromSeconds(1))) saves++;
            if (players.LastOrDefault() != reader.Details.Players) players.Add(reader.Details.Players);
        }
        Assert.Equal([1, 2, 3, 2, null], players);
        Assert.Equal(1, saves);
        Assert.Equal(new(false, null, DateTimeOffset.UnixEpoch.AddSeconds(11)), reader.Details);
    }

    [Fact]
    public void Unknown_wording_changes_nothing()
    {
        var reader = game.Rules.CreateLog();
        foreach (var line in new[] { "", "network: now hosting", "net: player one joined", "saved valley.save", "net: player 99999999999999999999 joined" })
            Assert.False(reader.Read(line, DateTimeOffset.Now));
        Assert.Equal(LiveDetails.None, reader.Details);
    }

    [Fact]
    public void Installed_build_is_found_in_another_library()
    {
        var (steam, library) = (Path.Combine(root, "steam"), Path.Combine(root, "library"));
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        Directory.CreateDirectory(Path.Combine(library, "steamapps"));
        Assert.Null(SteamLibrary.InstalledBuild(game.SteamAppId, steam));
        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"),
            "\"libraryfolders\"\n{\n\t\"1\"\n\t{\n\t\t\"path\"\t\t\"" + library.Replace(@"\", @"\\") + "\"\n\t}\n}");
        File.WriteAllText(Path.Combine(library, "steamapps", "appmanifest_5275590.acf"), "\"AppState\"\n{\n\t\"buildid\"\t\t\"27535554\"\n}");
        Assert.Equal("27535554", SteamLibrary.InstalledBuild(game.SteamAppId, steam));
        Assert.True(SteamLibrary.IsOlder("27535554", "27535555"));
        Assert.False(SteamLibrary.IsOlder("27535554", "27535554"));
        Assert.False(SteamLibrary.IsOlder(null, "27535554"));
    }
}

using System.Text;
using Crewtorch.Core;
using Crewtorch.Games.ScheduleOne;

namespace Crewtorch.Games.Tests;

/// <summary>The saves are made up, but have the names and fields of real ones.</summary>
public sealed class ScheduleOneTests : IDisposable
{
    static readonly SteamId Anna = new(76561198000000001), Ben = new(76561198000000002), Cleo = new(76561198000000003), Dave = new(76561198000000004);
    readonly string root = Directory.CreateTempSubdirectory("crewtorch-schedule-").FullName;
    readonly ScheduleOneRules rules = new();
    readonly Game game;
    readonly string saves;

    public ScheduleOneTests()
    {
        game = new Game(new("schedule-1", "Schedule I", 3164500, "Schedule I", "%USERPROFILE%/AppData/LocalLow/TVGS/Schedule I/Saves/{steamId}", null, "schedule-1", true), rules).In(root);
        saves = game.SaveFolder(Anna);
        Directory.CreateDirectory(saves);
    }

    public void Dispose() => Directory.Delete(root, true);

    static void Write(string folder, string name, string content)
    {
        var path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    string Save(int slot, string name = "Night Kitchen", long seed = 123456, double played = 3600.5, SteamId? host = null, params SteamId[] guests)
    {
        var folder = Path.Combine(saves, "SaveGame_" + slot);
        Write(folder, "Game.json", $$"""{ "DataType": "GameData", "GameVersion": "0.3.5f3", "OrganisationName": "{{name}}", "Seed": {{seed}} }""");
        Write(folder, "Time.json", FormattableString.Invariant($$"""{ "TimeOfDay": 930, "ElapsedDays": 4, "Playtime": {{played}} }"""));
        Write(folder, "Properties/Barn/Objects/a.json", "[1, 2]");
        Player(folder, "0", host ?? Anna);
        foreach (var guest in guests) Player(folder, guest.Value.ToString(), guest);
        return folder;
    }

    static void Player(string folder, string name, SteamId player)
    {
        Write(folder, $"Players/Player_{name}/Player.json", $$"""{ "PlayerCode": "{{player.Value}}" }""");
        Write(folder, $"Players/Player_{name}/Inventory.json", $$"""{ "of": {{player.Value}} }""");
    }

    byte[] Pack(string folder)
    {
        using var to = new MemoryStream();
        FolderPackage.Pack(folder, rules, to);
        return to.ToArray();
    }

    string Place(byte[] package, SteamId player)
    {
        var to = Path.Combine(root, Guid.NewGuid().ToString("N"));
        FolderPackage.Unpack(new MemoryStream(package), to, rules, player);
        return to;
    }

    [Fact]
    public void Saves_are_listed_with_name_and_playtime()
    {
        Assert.EndsWith(Path.Combine("LocalLow", "TVGS", "Schedule I", "Saves", "76561198000000001"), saves);
        Save(1);
        Save(4, "Zweite Küche", played: 90);
        Write(saves, "steam_autocloud.vdf", "x");
        Directory.CreateDirectory(Path.Combine(saves, "SaveGame_5"));
        var found = game.FindSaves(Anna)!;
        Assert.Equal([("SaveGame_1", "Night Kitchen", new TimeSpan(1, 0, 0)), ("SaveGame_4", "Zweite Küche", new(0, 1, 30))],
            found.Select(s => (s.FileName, s.Info.Title, rules.Played(s.Info.Progress))));
        Assert.All(found, s => Assert.True(s.Size > 200 && s.SavedAt > DateTimeOffset.UtcNow.AddHours(-1)));
    }

    [Fact]
    public void First_free_slot_is_used_and_none_when_all_are_used()
    {
        var info = game.Read(Save(1))!;
        Assert.Equal("SaveGame_2", rules.FreeSlot(info, ["SaveGame_1", "savegame_4", "SaveGame_5"]));
        Assert.Null(rules.FreeSlot(info, ["SaveGame_1", "SaveGame_2", "SaveGame_3", "SaveGame_4", "SaveGame_5"]));
        Assert.Equal("Load Night Kitchen in slot 2.", rules.HowToLoad("SaveGame_2", info, default).ToString());
    }

    [Fact]
    public void Another_save_and_older_progress_are_noticed()
    {
        var known = game.Read(Save(1))!;
        Assert.True(rules.IsSameWorld(known, game.Read(Save(1, "Renamed", played: 3700))!));
        Assert.False(rules.IsSameWorld(known, game.Read(Save(1, played: 3000))!));
        Assert.False(rules.IsSameWorld(known, game.Read(Save(1, seed: 5, played: 4000))!));
    }

    [Theory]
    [InlineData("Game.json", "{ \"Seed\": 5, \"Organ")]
    [InlineData("Game.json", "{ }")]
    [InlineData("Time.json", "")]
    [InlineData("Time.json", "{ \"Playtime\": -1 }")]
    [InlineData("Properties/Barn/Objects/a.json", "[1, 2")]
    [InlineData("Players/Player_0/Player.json", "{")]
    public void Half_written_saves_are_not_saves(string file, string content)
    {
        var folder = Save(1);
        Write(folder, file, content);
        Assert.Null(game.Read(folder));
    }

    [Fact]
    public void Odd_values_cause_no_errors()
    {
        var folder = Save(1);
        Write(folder, "Game.json", """{ "OrganisationName": "\ud800", "Seed": 5 }""");
        Write(folder, "Players/Player_0/Player.json", """{ "PlayerCode": "\ud800" }""");
        Assert.Equal("Schedule I", Assert.Single(game.FindSaves(Anna)!).Info.Title);
        foreach (var progress in new[] { long.MinValue, -1, long.MaxValue })
        {
            Assert.True(rules.Played(progress) >= TimeSpan.Zero);
            Assert.True(new DirtTown.DirtTownRules().Played(progress) >= TimeSpan.Zero);
        }
    }

    [Fact]
    public void Nobody_loses_a_character_when_hosts_change()
    {
        var first = Pack(Save(1, host: Anna, guests: [Ben, Cleo]));
        string Owner(string folder, string name) => File.ReadAllText(Path.Combine(folder, "Players", "Player_" + name, "Inventory.json"));

        var bens = Place(first, Ben);
        Assert.Contains(Ben.Value.ToString(), Owner(bens, "0"));
        Assert.Contains(Anna.Value.ToString(), Owner(bens, Anna.Value.ToString()));
        Assert.Contains(Cleo.Value.ToString(), Owner(bens, Cleo.Value.ToString()));
        Assert.Equal(first, Pack(bens));

        // Dave has never joined. The game makes a new character for him.
        var daves = Place(Pack(bens), Dave);
        Assert.False(Directory.Exists(Path.Combine(daves, "Players", "Player_0")));
        Player(daves, "0", Dave);

        var annas = Place(Pack(daves), Anna);
        Assert.Contains(Anna.Value.ToString(), Owner(annas, "0"));
        foreach (var guest in new[] { Ben, Cleo, Dave }) Assert.Contains(guest.Value.ToString(), Owner(annas, guest.Value.ToString()));
        Assert.Equal(4, Directory.GetDirectories(Path.Combine(annas, "Players")).Length);
    }

    [Fact]
    public void Game_is_hidden_until_it_was_tried_with_real_saves()
    {
        var all = Game.Load(typeof(Game).Assembly.GetManifestResourceStream("games.json")!);
        Assert.True(all.Single(g => g.Id == "schedule-1").IsPreview);
        Assert.DoesNotContain(Game.All, g => g.IsPreview);
    }
}

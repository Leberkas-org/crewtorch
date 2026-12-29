using System.Formats.Tar;
using System.Text;
using Crewtorch.Core;

namespace Crewtorch.Games.Tests;

public sealed class FolderPackageTests : IDisposable
{
    sealed class Rules : IFolderRules
    {
        public TimeSpan Settled => TimeSpan.FromSeconds(5);
        public int MostFiles => 20;
        public long MostBytes => 10_000;
        public string HostFolder => "Players/Player_0";
        public string? FolderOfHost(Func<string, byte[]?> read) => read("Players/Player_0/Player.json") is { } json ? "Players/Player_" + Encoding.UTF8.GetString(json) : null;
        public string FolderOf(SteamId player) => "Players/Player_" + player.Value;
    }

    static readonly SteamId Anna = new(76561198000000001), Ben = new(76561198000000002), Cleo = new(76561198000000003);
    readonly Rules rules = new();
    readonly string root = Directory.CreateTempSubdirectory("crewtorch-package-").FullName;

    public void Dispose() => Directory.Delete(root, true);

    string Folder(string name, params (string Name, string Content)[] files)
    {
        var folder = Path.Combine(root, name);
        Directory.CreateDirectory(folder);
        foreach (var (file, content) in files)
        {
            var path = Path.Combine(folder, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
        return folder;
    }

    byte[] Pack(string folder, SteamId? player = null)
    {
        using var to = new MemoryStream();
        FolderPackage.Pack(folder, rules, to, player);
        return to.ToArray();
    }

    string Unpack(byte[] package, SteamId player)
    {
        var to = Path.Combine(root, "to-" + Guid.NewGuid().ToString("N"));
        FolderPackage.Unpack(new MemoryStream(package), to, rules, player);
        return to;
    }

    static Dictionary<string, string> Files(string folder) => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
        .ToDictionary(f => Path.GetRelativePath(folder, f).Replace('\\', '/'), File.ReadAllText);

    static readonly (string, string)[] Hosted =
    [
        ("Game.json", "game"), ("Players/Player_0/Player.json", "76561198000000001"), ("Players/Player_0/Inventory.json", "anna's"),
        ("Players/Player_76561198000000002/Player.json", "76561198000000002"), ("Players/Player_76561198000000002/Inventory.json", "ben's"), ("Straße/ü.json", "ß"),
    ];

    [Fact]
    public void Same_content_gives_the_same_package_whatever_the_order_and_time()
    {
        var a = Folder("a", Hosted);
        var b = Folder("b", [.. Hosted.Reverse()]);
        foreach (var file in Directory.EnumerateFiles(b, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(file, new(2020, 1, 1));
        Assert.Equal(Pack(a), Pack(b));
        File.WriteAllText(Path.Combine(b, "Game.json"), "gamf");
        Assert.NotEqual(Pack(a), Pack(b));
    }

    [Fact]
    public void Every_player_who_hosts_gets_their_own_character()
    {
        var package = Pack(Folder("a", Hosted));
        Assert.Equal(Hosted.ToDictionary(), Files(Unpack(package, Anna)));

        var bens = Files(Unpack(package, Ben));
        Assert.Equal("ben's", bens["Players/Player_0/Inventory.json"]);
        Assert.Equal("anna's", bens["Players/Player_76561198000000001/Inventory.json"]);
        Assert.Equal(Hosted.Length, bens.Count);

        // Cleo has never joined, so nobody's character becomes the host's.
        var cleos = Files(Unpack(package, Cleo));
        Assert.DoesNotContain(cleos.Keys, k => k.Contains("Player_0/"));
        Assert.Equal(Hosted.Length, cleos.Count);

        foreach (var player in new[] { Anna, Ben, Cleo }) Assert.Equal(package, Pack(Unpack(package, player)));
    }

    [Fact]
    public void Character_without_a_name_belongs_to_the_player_of_this_PC()
    {
        var package = Pack(Folder("a", ("Players/Player_76561198000000002/Inventory.json", "ben's"), ("Game.json", "game")));
        var bens = Unpack(package, Ben);
        Assert.True(File.Exists(Path.Combine(bens, "Players", "Player_0", "Inventory.json")));
        Assert.Equal(package, Pack(bens, Ben));
    }

    [Fact]
    public void Old_guest_character_of_the_host_is_left_out()
    {
        var package = Pack(Folder("a", [.. Hosted, ("Players/Player_76561198000000001/Inventory.json", "old")]));
        Assert.Equal("anna's", Files(Unpack(package, Ben))["Players/Player_76561198000000001/Inventory.json"]);
    }

    [Fact]
    public void Empty_folders_and_long_names_are_kept()
    {
        var folder = Folder("a", (string.Join('/', Enumerable.Repeat("a_rather_long_folder_name", 7)) + "/file.json", "x"));
        Directory.CreateDirectory(Path.Combine(folder, "Empty", "Inside"));
        var to = Unpack(Pack(folder), Anna);
        Assert.Equal(Files(folder), Files(to));
        Assert.True(Directory.Exists(Path.Combine(to, "Empty", "Inside")));
    }

    [Theory]
    [InlineData("../../startup.bat")]
    [InlineData("a/../../startup.bat")]
    [InlineData("/startup.bat")]
    [InlineData("C:/startup.bat")]
    [InlineData("a\\..\\..\\startup.bat")]
    [InlineData("a//b")]
    [InlineData("a./b")]
    [InlineData("a:stream")]
    [InlineData("con")]
    [InlineData("a/NUL.txt")]
    [InlineData("GAME.JSON")] // The same file as the other one on Windows.
    [InlineData("Players/Player_0/x.json")] // Collides with the character of the host after renaming.
    public void Harmful_names_write_nothing(string name) =>
        Refuses(Tar(("Game.json", "x", TarEntryType.RegularFile), ("Players/Player_76561198000000001/x.json", "x", TarEntryType.RegularFile), (name, "x", TarEntryType.RegularFile)));

    [Fact]
    public void Links_too_many_and_too_large_files_write_nothing()
    {
        Refuses(Tar(("link", "", TarEntryType.SymbolicLink)));
        Refuses(Tar(("link", "", TarEntryType.HardLink)));
        Refuses(Tar([.. Enumerable.Range(0, 21).Select(i => ($"f{i}", "x", TarEntryType.RegularFile))]));
        Refuses(Tar(("large", new string('x', 10_001), TarEntryType.RegularFile)));
        Refuses("not a package"u8.ToArray());
        Refuses(Pack(Folder("a", Hosted))[..2000]);
        Refuses([]);
    }

    [Fact]
    public void Links_and_too_much_content_are_not_packed()
    {
        Assert.Throws<BadPackageException>(() => Pack(Folder("many", [.. Enumerable.Range(0, 21).Select(i => ($"f{i}", "x"))])));
        Assert.Throws<BadPackageException>(() => Pack(Folder("large", ("large", new string('x', 10_001)))));
        var folder = Folder("link", ("a", "x"));
        try { File.CreateSymbolicLink(Path.Combine(folder, "secret"), Path.Combine(root, "large", "large")); }
        catch (IOException) { return; } // Windows allows links only to developers and administrators.
        Assert.Throws<BadPackageException>(() => Pack(folder));
    }

    void Refuses(byte[] package)
    {
        var before = Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories);
        Assert.Throws<BadPackageException>(() => FolderPackage.Unpack(new MemoryStream(package), Path.Combine(root, "to"), rules, Anna));
        Assert.Equal(before, Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories));
    }

    static byte[] Tar(params (string Name, string Content, TarEntryType Type)[] entries)
    {
        var stream = new MemoryStream();
        using (var tar = new TarWriter(stream, TarEntryFormat.Ustar, leaveOpen: true))
            foreach (var (name, content, type) in entries)
            {
                var entry = new UstarTarEntry(type, name);
                if (type == TarEntryType.RegularFile) entry.DataStream = new MemoryStream(Encoding.UTF8.GetBytes(content));
                else entry.LinkName = "../secret";
                tar.WriteEntry(entry);
            }
        return stream.ToArray();
    }
}

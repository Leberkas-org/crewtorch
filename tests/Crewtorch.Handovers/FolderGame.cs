using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Crewtorch.Games;
using Crewtorch.Games.ScheduleOne;

/// <summary>Writes saves like Schedule I: a folder with hundreds of files, one after another.</summary>
static class FolderGame
{
    const int Files = 300;
    static readonly ScheduleOneRules Rules = new();

    /// <summary>The hash of the package that the client makes of this folder.</summary>
    public static string Hash(string save)
    {
        using var package = new MemoryStream();
        FolderPackage.Pack(save, Rules, package);
        return Convert.ToHexStringLower(SHA256.HashData(package.ToArray()));
    }

    public static void Create(string save, string player)
    {
        Write(save, "Game.json", """{ "OrganisationName": "World", "Seed": 7 }""");
        Save(save, player, 1, new(1), int.MaxValue);
    }

    /// <summary>Starts with a copy of a real save.</summary>
    public static void Copy(string from, string save)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(save, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
    }

    static void Write(string save, string name, string content)
    {
        var path = Path.Combine(save, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    static void Save(string save, string player, long played, Random random, int stopAt, bool isCut = false)
    {
        Write(save, "Players/Player_0/Player.json", $$"""{ "PlayerCode": "{{player}}" }""");
        for (var i = 0; i < Files; i++)
        {
            var content = $$"""{ "Number": {{i}}, "Changed": {{(random.Next(3) == 0 ? played : 0)}}, "Text": "{{new string((char)('a' + (i % 26)), 200 * (i % 100))}}" }""";
            var name = $"Properties/Place{i % 7}/Objects/{i}.json";
            if (i == stopAt)
            {
                if (isCut) Write(save, name, content[..(content.Length / 2)]);
                return;
            }
            Write(save, name, content);
            if (i == Files / 2) Write(save, "Time.json", $$"""{ "Playtime": {{played}} }""");
            if (i % 30 == 0) Thread.Sleep(random.Next(20));
        }
    }

    public static int Play(string save, int saves, int crash, string report, string player)
    {
        var random = new Random();
        var character = Path.Combine(save, "Players", "Player_0", "Player.json");
        if (File.Exists(character) && !File.ReadAllText(character).Contains(player, StringComparison.Ordinal)) return 5;
        using var time = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(save, "Time.json")));
        var played = (long)time.RootElement.GetProperty("Playtime").GetDouble();
        for (var i = 0; i < saves + crash; i++)
        {
            // A good save has to be left alone long enough to be copied. The real game waits minutes.
            Thread.Sleep(i == saves ? 10_000 : random.Next(300, 2500));
            // Every second crash happens between two files, so that no file looks damaged.
            var isCut = random.Next(2) == 0;
            Save(save, player, ++played, random, i == saves ? random.Next(20, Files) : int.MaxValue, isCut);
            if (i == saves) return isCut ? 1 : 3;
            File.AppendAllText(report, Hash(save) + "\n");
        }
        Thread.Sleep(random.Next(500));
        return 0;
    }
}

using System.Text;
using System.Text.Json;
using Crewtorch.Core;
using Crewtorch.Games;
using Crewtorch.Games.DirtTown;

namespace Crewtorch.Client.Tests;

/// <summary>Dirt Town as if it kept a world in a folder with many files, so the same tests can check both kinds of games.</summary>
sealed class FolderTown : IGameRules, IFolderRules
{
    readonly IGameRules inner = new DirtTownRules();

    public static Game Game { get; } = new(new("folder-town", "Dirt Town", 5275590, "dirttown", "%APPDATA%/Dirt Town/{steamAccountId}/saves", null, ""), new FolderTown());

    public IFolderRules Folder => this;
    public TimeSpan Settled => TimeSpan.FromSeconds(3);
    public int MostFiles => 100;
    public long MostBytes => 10_000_000;
    public string HostFolder => "Players/Player_0";
    public string FolderOf(SteamId player) => "Players/Player_" + player.Value;
    public string? FolderOfHost(Func<string, byte[]?> read) =>
        read("Players/Player_0/Player.json") is { } json && IsJson(json) ? "Players/Player_" + JsonDocument.Parse(json).RootElement.GetProperty("PlayerCode").GetString() : null;

    public SaveInfo? Read(Stream package)
    {
        SaveInfo? info = null;
        var isComplete = true;
        try
        {
            FolderPackage.ReadFiles(package, (name, content) =>
            {
                using var copy = new MemoryStream();
                content.CopyTo(copy);
                copy.Position = 0;
                if (name == Shape.Main) info = inner.Read(copy);
                else isComplete &= IsJson(copy.ToArray());
            });
        }
        catch (BadPackageException) { return null; }
        return isComplete ? info : null;
    }

    static bool IsJson(byte[] content)
    {
        try { JsonDocument.Parse(content).Dispose(); return true; }
        catch (JsonException) { return false; }
    }

    public string SharedFileName(SaveInfo info) => inner.SharedFileName(info);
    public bool IsSaveFileName(string fileName) => inner.IsSaveFileName(fileName);
    public string? FreeSlot(SaveInfo info, IReadOnlyCollection<string> existingFileNames) => inner.FreeSlot(info, existingFileNames);
    public bool IsSameWorld(SaveInfo known, SaveInfo now) => inner.IsSameWorld(known, now);
    public Sentence HowToLoad(string fileName, SaveInfo info, DateTimeOffset savedAt) => inner.HowToLoad(fileName, info, savedAt);
    public TimeSpan Played(long progress) => inner.Played(progress);
    public IGameLog CreateLog() => inner.CreateLog();
}

/// <summary>How a save looks in the game folder. A test only cares about its content.</summary>
abstract class Shape
{
    public const string Main = "world.dat";
    public static readonly Shape File = new SingleFile(), Folder = new WholeFolder();

    public abstract Game Game { get; }

    /// <summary>What the app sends to the server.</summary>
    public abstract byte[] Package(byte[] content);
    public abstract byte[] Content(byte[] package);

    /// <summary>The file with the content.</summary>
    public abstract string FileIn(string path);
    public abstract bool Exists(string path);
    public abstract void Delete(string path);

    /// <summary>Writes like the game does: slowly, and in several steps.</summary>
    public abstract void Write(string path, byte[] content, SteamId player, DateTime now, TimeSpan pause);

    sealed class SingleFile : Shape
    {
        public override Game Game => Game.Find("dirt-town")!;
        public override byte[] Package(byte[] content) => content;
        public override byte[] Content(byte[] package) => package;
        public override string FileIn(string path) => path;
        public override bool Exists(string path) => System.IO.File.Exists(path);
        public override void Delete(string path) => System.IO.File.Delete(path);

        public override void Write(string path, byte[] content, SteamId player, DateTime now, TimeSpan pause)
        {
            if (Exists(path)) System.IO.File.Move(path, path + ".backup", overwrite: true);
            Slowly(path, content, pause);
            System.IO.File.SetLastWriteTimeUtc(path, now);
            Delete(path + ".backup");
        }
    }

    sealed class WholeFolder : Shape
    {
        public override Game Game => FolderTown.Game;

        public override byte[] Package(byte[] content)
        {
            var folder = Directory.CreateTempSubdirectory("crewtorch-shape-").FullName;
            Write(folder, content, new(76561198000000002), DateTime.UtcNow, TimeSpan.Zero);
            using var package = new MemoryStream();
            FolderPackage.Pack(folder, (IFolderRules)Game.Rules, package);
            Directory.Delete(folder, true);
            return package.ToArray();
        }

        public override byte[] Content(byte[] package)
        {
            byte[] main = [];
            FolderPackage.ReadFiles(new MemoryStream(package), (name, content) =>
            {
                if (name != Main) return;
                using var copy = new MemoryStream();
                content.CopyTo(copy);
                main = copy.ToArray();
            });
            return main;
        }

        public override string FileIn(string path) => Path.Combine(path, Main);
        public override bool Exists(string path) => Directory.Exists(path);
        public override void Delete(string path) { if (Exists(path)) Directory.Delete(path, true); }

        public override void Write(string path, byte[] content, SteamId player, DateTime now, TimeSpan pause)
        {
            var host = Path.Combine(path, "Players", "Player_0", "Player.json");
            Directory.CreateDirectory(Path.GetDirectoryName(host)!);
            if (!System.IO.File.Exists(host)) System.IO.File.WriteAllText(host, $$"""{ "PlayerCode": "{{player.Value}}" }""");
            for (var i = 0; i < 3; i++)
            {
                var part = Path.Combine(path, "Things", $"{i}.json");
                Directory.CreateDirectory(Path.GetDirectoryName(part)!);
                Slowly(part, Encoding.UTF8.GetBytes($$"""{ "size": {{content.Length}}, "part": {{i}} }"""), pause);
                System.IO.File.SetLastWriteTimeUtc(part, now);
            }
            Slowly(Path.Combine(path, Main), content, pause);
            System.IO.File.SetLastWriteTimeUtc(Path.Combine(path, Main), now);
        }
    }

    static void Slowly(string path, byte[] content, TimeSpan pause)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        foreach (var part in content.Chunk(Math.Max(1, content.Length / 3)))
        {
            file.Write(part);
            file.Flush();
            if (pause > TimeSpan.Zero) Thread.Sleep(pause);
        }
    }
}

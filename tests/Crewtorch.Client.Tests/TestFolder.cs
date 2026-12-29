using System.Buffers.Binary;
using System.Text;
using Crewtorch.Core;
using Crewtorch.Games;

namespace Crewtorch.Client.Tests;

/// <summary>A PC in a temporary folder.</summary>
public sealed class TestFolder : IDisposable
{
    public static readonly SteamId Player = new(76561198000000001);

    public string Root { get; } = Directory.CreateTempSubdirectory("crewtorch-client-").FullName;
    public Game Game { get; }
    public string Saves { get; }

    public TestFolder()
    {
        Game = Game.Find("dirt-town")!.In(Root);
        Saves = Game.SaveFolder(Player);
        Directory.CreateDirectory(Saves);
    }

    public string InGame(string name) => Path.Combine(Saves, name);
    public string InLibrary(string name) => Path.Combine(Root, "library", name);

    public static byte[] Save(uint tick, string body = "ground", string site = "valley", ulong mark = 7)
    {
        var path = Encoding.UTF8.GetBytes($"sites/{site}/{site}.toml");
        var head = new byte[28 + path.Length];
        "DIGSAVEG"u8.CopyTo(head);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(8), 41);
        BinaryPrimitives.WriteUInt64LittleEndian(head.AsSpan(12), mark);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(20), (uint)path.Length);
        path.CopyTo(head, 24);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(24 + path.Length), tick);
        return [.. head, .. Encoding.UTF8.GetBytes(body), 0, 0, 0, 0, 2, 0, 0, 0, 5, .. "dozer"u8, 5, .. "truck"u8];
    }

    public static string Write(string path, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return Files.SaveFiles.Hash(path);
    }

    public void Dispose() => Directory.Delete(Root, true);
}

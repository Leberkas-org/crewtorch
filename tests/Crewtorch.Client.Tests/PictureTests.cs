using System.Security.Cryptography;
using Crewtorch.Client.Files;
using Crewtorch.Client.Server;

namespace Crewtorch.Client.Tests;

public sealed class PictureTests : IDisposable
{
    readonly string folder = Path.Combine(Directory.CreateTempSubdirectory("crewtorch-pictures-").FullName, "pictures");
    readonly Dictionary<string, byte[]> server = [];
    readonly List<string> asked = [];

    public void Dispose() => Directory.Delete(Path.GetDirectoryName(folder)!, true);

    Pictures Open() => new(folder);

    Task Load(Pictures pictures, params string[] hashes) => pictures.Load([.. hashes], (hash, _) =>
    {
        asked.Add(hash);
        return server.TryGetValue(hash, out var image) ? Task.FromResult(image) : throw new RefusedException(new("Not found.", 404, "NotFound"));
    }, default);

    string Add(params byte[] image)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(image));
        server[hash] = image;
        return hash;
    }

    [Fact]
    public async Task Picture_is_loaded_once_and_there_after_a_restart()
    {
        var (hash, pictures) = (Add(1, 2, 3), Open());
        Assert.Null(pictures.FileOf(hash));
        await Load(pictures, hash);
        await Load(pictures, hash);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(pictures.FileOf(hash)!));
        Assert.Single(asked);
        Assert.NotNull(Open().FileOf(hash));
        Assert.Null(pictures.FileOf(null));
    }

    [Fact]
    public async Task Wrong_content_and_missing_pictures_are_not_kept_and_not_asked_for_again()
    {
        var (wrong, good, missing) = (Add(1), Add(2), new string('a', 64));
        server[wrong] = [9];
        var pictures = Open();
        await Load(pictures, wrong, missing, good);
        Assert.Null(pictures.FileOf(wrong));
        Assert.Null(pictures.FileOf(missing));
        Assert.NotNull(pictures.FileOf(good));
        Assert.False(pictures.NeedsWork([wrong, missing, good]));
        Assert.Single(Directory.GetFiles(folder));
    }

    [Theory]
    [InlineData("../../account.json")]
    [InlineData("")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task Name_that_is_no_hash_is_ignored(string name)
    {
        var pictures = Open();
        await Load(pictures, name);
        Assert.Empty(asked);
        Assert.Null(pictures.FileOf(name));
    }

    [Fact]
    public async Task Unused_pictures_are_removed_after_a_start()
    {
        var (old, kept) = (Add(1), Add(2));
        await Load(Open(), old, kept);
        var pictures = Open();
        Assert.True(pictures.NeedsWork([kept]));
        await Load(pictures, kept);
        Assert.Null(pictures.FileOf(old));
        Assert.Equal(pictures.FileOf(kept), Assert.Single(Directory.GetFiles(folder)));
        Assert.False(pictures.NeedsWork([kept]));
    }

    [Fact]
    public async Task Lost_connection_is_tried_again()
    {
        var (hash, pictures) = (Add(1), Open());
        await Assert.ThrowsAsync<ServerUnreachableException>(() => pictures.Load([hash], (_, _) => throw new ServerUnreachableException(new(Say.ServerUnreachable)), default));
        Assert.True(pictures.NeedsWork([hash]));
        await Load(pictures, hash);
        Assert.NotNull(pictures.FileOf(hash));
    }
}

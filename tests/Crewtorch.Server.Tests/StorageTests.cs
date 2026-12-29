using System.Net;
using Crewtorch.Protocol;
using Crewtorch.Server.Storage;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace Crewtorch.Server.Tests;

public sealed class StorageTests(Mongo mongo) : IClassFixture<Mongo>, IDisposable
{
    readonly TestServer server = new(mongo.ConnectionString);

    public void Dispose() => server.Dispose();

    static byte[] Bytes(int size, int seed = 1)
    {
        var data = new byte[size];
        new Random(seed).NextBytes(data);
        return data;
    }

    [Fact]
    public async Task Save_comes_back_exactly_and_only_missing_parts_are_sent()
    {
        var (anna, ben, _, group) = await server.Friends();
        var content = Bytes(7 * Wire.ChunkSize + 12345);
        var (version, chunks) = Friend.Save(content);
        Assert.Equal(8, chunks.Count);
        for (var i = 0; i < 6; i++) await anna.PutChunk(group, version.Files[0].Chunks[i], chunks[i]);

        var add = new AddWorld(Guid.NewGuid(), Guid.NewGuid(), "Valley", "dirt-town", version);
        var problem = await anna.PostRefused(Codes.DataMissing, $"/v1/groups/{group}/worlds", add);
        Assert.Equal(version.Files[0].Chunks.Skip(6), problem.Missing);
        Assert.Equal(2, await anna.Upload(group, version, chunks));

        var world = await anna.Post<World>($"/v1/groups/{group}/worlds", add);
        Assert.True((await ben.Download(group, world.Head)).AsSpan().SequenceEqual(content));
    }

    [Fact]
    public async Task Damaged_or_oversized_data_is_refused()
    {
        var (anna, _, _, group) = await server.Friends();
        var hash = Friend.Save("right").Version.Files[0].Sha256;
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await anna.PutChunk(group, hash, "wrong"u8.ToArray())).StatusCode);
        var (large, _) = Friend.Save(Bytes(Wire.ChunkSize));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge,
            (await anna.PutChunk(group, large.Files[0].Sha256, Bytes(Wire.ChunkSize + 1))).StatusCode);
        Assert.Equal(0, await server.Db.Chunks.CountDocumentsAsync(_ => true));
    }

    [Fact]
    public async Task File_that_does_not_match_its_own_hash_is_refused()
    {
        var (anna, _, _, group) = await server.Friends();
        var (version, chunks) = Friend.Save("content");
        await anna.Upload(group, version, chunks);
        version = version with { Files = [version.Files[0] with { Sha256 = new string('a', 64) }] };
        await anna.PostRefused(Codes.DataDamaged, $"/v1/groups/{group}/worlds", new AddWorld(Guid.NewGuid(), Guid.NewGuid(), "V", "g", version));
    }

    [Theory]
    [InlineData("../valley.save")]
    [InlineData("/valley.save")]
    [InlineData("a//b")]
    [InlineData("C:/valley.save")]
    [InlineData("a\\b")]
    [InlineData("...")]
    [InlineData("valley.save ")]
    [InlineData("")]
    public async Task Dangerous_file_names_are_refused(string path)
    {
        var (anna, _, _, group) = await server.Friends();
        var (version, chunks) = Friend.Save("content");
        await anna.Upload(group, version, chunks);
        version = version with { Files = [version.Files[0] with { Path = path }] };
        await anna.PostRefused(Codes.InvalidRequest, $"/v1/groups/{group}/worlds", new AddWorld(Guid.NewGuid(), Guid.NewGuid(), "V", "g", version));
    }

    [Fact]
    public async Task Another_group_with_the_same_data_stays_unknown()
    {
        var (anna, _, _, first) = await server.Friends();
        await anna.AddWorld(first, content: "same");
        var second = await anna.Post<Group>("/v1/groups", new CreateGroup("Other"));
        var hash = Friend.Save("same").Version.Files[0].Sha256;
        Assert.Equal([hash], (await anna.Post<MissingChunks>($"/v1/groups/{second.Id}/chunks/missing", new FindMissingChunks([hash]))).Hashes);
        await anna.Refused(Codes.NotFound, HttpMethod.Get, $"/v1/groups/{second.Id}/chunks/{hash}");
    }

    [Fact]
    public async Task Cleanup_leaves_running_uploads_alone()
    {
        var (anna, _, _, group) = await server.Friends();
        var store = server.Services.GetRequiredService<ChunkStore>();
        var world = await anna.AddWorld(group);
        var (waiting, chunks) = Friend.Save("not committed yet", world.Head.Id);
        var (forgotten, others) = Friend.Save("never committed");
        await anna.Upload(group, waiting, chunks);
        await anna.Upload(group, forgotten, others);

        server.Clock.Advance(TimeSpan.FromHours(20));
        await anna.Upload(group, waiting, chunks);
        server.Clock.Advance(TimeSpan.FromHours(20));
        await store.CleanUp(default);
        Assert.Equal(forgotten.Files[0].Chunks, await store.FindMissing(group, forgotten.Files[0].Chunks, default));

        var session = await anna.Host(world);
        await anna.Post<Done>($"{Friend.Url(world)}/runs", new CommitRunRequest(Guid.NewGuid(), session, waiting));
        server.Clock.Advance(TimeSpan.FromDays(30));
        await store.CleanUp(default);
        foreach (var version in await anna.History(world)) await anna.Download(group, version);
        Assert.Equal(2, (await anna.History(world)).Count);
    }

    [Fact]
    public async Task Removed_versions_free_their_data_a_day_later()
    {
        using var small = new TestServer(mongo.ConnectionString, ("CREWTORCH_KEEP_RUNS", "2"));
        var (anna, _, _, group) = await small.Friends();
        var world = await anna.AddWorld(group, content: "0");
        var session = await anna.Host(world);
        var head = world.Head.Id;
        for (var i = 1; i <= 3; i++)
        {
            small.Clock.Advance(TimeSpan.FromHours(1));
            head = await anna.Play(world, session, head, i.ToString());
        }
        Assert.Equal(2, (await anna.History(world)).Count);
        Assert.Equal(2, await small.Db.Versions.CountDocumentsAsync(_ => true));

        var housekeeping = small.Services.GetRequiredService<Housekeeping>();
        await housekeeping.Run(default);
        Assert.Equal(4, await small.Db.Chunks.CountDocumentsAsync(_ => true));
        small.Clock.Advance(TimeSpan.FromHours(25));
        await housekeeping.Run(default);
        Assert.Equal(2, await small.Db.Chunks.CountDocumentsAsync(_ => true));
    }

    [Fact]
    public async Task Side_copies_expire_without_anybody_doing_something()
    {
        var (anna, ben, _, group) = await server.Friends();
        var world = await anna.AddWorld(group);
        await ben.SideCopy(world, world.Head.Id, "side");
        Assert.Equal(2, (await anna.History(world)).Count);
        server.Clock.Advance(TimeSpan.FromDays(31));
        await server.Services.GetRequiredService<Housekeeping>().Run(default);
        Assert.Equal(world.Head.Id, (await anna.History(world)).Single().Id);
    }

    [Fact]
    public async Task Full_group_cannot_start_anything_but_can_finish()
    {
        using var small = new TestServer(mongo.ConnectionString, ("CREWTORCH_GROUP_LIMIT_MB", "1"));
        var (anna, ben, _, group) = await small.Friends();
        var world = await anna.AddWorld(group);
        var other = await anna.AddWorld(group, "Other", "o");
        var session = await ben.Host(world);
        var (version, chunks) = Friend.Save(Bytes(1 << 20), world.Head.Id);
        await ben.Upload(group, version, chunks);
        var last = (await ben.Post<Done>($"{Friend.Url(world)}/runs", new CommitRunRequest(Guid.NewGuid(), session, version))).HeadId;

        last = await ben.Play(world, session, last, "over the limit");
        await anna.SideCopy(world, last, "side");
        await ben.HandBack(world, session, last);
        await ben.PostRefused(Codes.GroupFull, $"{Friend.Url(other)}/host", new TakeHostingRequest(Guid.NewGuid(), Guid.NewGuid()));
        await anna.PostRefused(Codes.GroupFull, $"/v1/groups/{group}/worlds",
            new AddWorld(Guid.NewGuid(), Guid.NewGuid(), "New", "g", Friend.Save("start").Version));
    }

    [Fact]
    public async Task Too_large_version_is_refused()
    {
        using var small = new TestServer(mongo.ConnectionString, ("CREWTORCH_MAX_VERSION_MB", "1"));
        var (anna, _, _, group) = await small.Friends();
        await anna.PostRefused(Codes.VersionTooLarge, $"/v1/groups/{group}/worlds",
            new AddWorld(Guid.NewGuid(), Guid.NewGuid(), "V", "g", Friend.Save(Bytes((1 << 20) + 1)).Version));
    }
}

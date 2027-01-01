using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;

namespace Crewtorch.Server.Data;

sealed class Database
{
    static Database() => BsonSerializer.TryRegisterSerializer(new GuidSerializer(GuidRepresentation.Standard));

    readonly IMongoDatabase db;

    public Database(ServerSettings settings)
    {
        var client = MongoClientSettings.FromConnectionString(settings.MongoDb);
        client.ServerSelectionTimeout = TimeSpan.FromSeconds(5);
        db = new MongoClient(client).GetDatabase(settings.Database, new MongoDatabaseSettings
        {
            WriteConcern = WriteConcern.WMajority.With(journal: true),
        });
        Users = db.GetCollection<UserDoc>("users");
        Pictures = db.GetCollection<PictureDoc>("pictures");
        Devices = db.GetCollection<DeviceDoc>("devices");
        Logins = db.GetCollection<LoginDoc>("loginAttempts");
        Groups = db.GetCollection<GroupDoc>("groups");
        Invites = db.GetCollection<InviteDoc>("invites");
        Worlds = db.GetCollection<WorldDoc>("worlds");
        Versions = db.GetCollection<VersionDoc>("versions");
        Chunks = db.GetCollection<ChunkDoc>("chunks");
    }

    public IMongoCollection<UserDoc> Users { get; }
    public IMongoCollection<PictureDoc> Pictures { get; }
    public IMongoCollection<DeviceDoc> Devices { get; }
    public IMongoCollection<LoginDoc> Logins { get; }
    public IMongoCollection<GroupDoc> Groups { get; }
    public IMongoCollection<InviteDoc> Invites { get; }
    public IMongoCollection<WorldDoc> Worlds { get; }
    public IMongoCollection<VersionDoc> Versions { get; }
    public IMongoCollection<ChunkDoc> Chunks { get; }

    public async Task CreateIndexes(CancellationToken stop)
    {
        var expire = new CreateIndexOptions { ExpireAfter = TimeSpan.FromDays(1) };
        await Task.WhenAll(
            Devices.Indexes.CreateManyAsync(
            [
                new(Builders<DeviceDoc>.IndexKeys.Ascending(d => d.TokenHash), new CreateIndexOptions { Unique = true }),
                new(Builders<DeviceDoc>.IndexKeys.Ascending(d => d.SteamId)),
            ], stop),
            Logins.Indexes.CreateOneAsync(new CreateIndexModel<LoginDoc>(Builders<LoginDoc>.IndexKeys.Ascending(l => l.ExpiresAt), expire), cancellationToken: stop),
            // Expired invites stay for a while, so the player can be told that the link is too old.
            Invites.Indexes.CreateOneAsync(new CreateIndexModel<InviteDoc>(Builders<InviteDoc>.IndexKeys.Ascending(i => i.ExpiresAt),
                new CreateIndexOptions { ExpireAfter = TimeSpan.FromDays(30) }), cancellationToken: stop),
            Groups.Indexes.CreateOneAsync(new CreateIndexModel<GroupDoc>(Builders<GroupDoc>.IndexKeys.Ascending("Members.SteamId")), cancellationToken: stop),
            Pictures.Indexes.CreateOneAsync(new CreateIndexModel<PictureDoc>(Builders<PictureDoc>.IndexKeys.Ascending(p => p.Hash)), cancellationToken: stop),
            Worlds.Indexes.CreateOneAsync(new CreateIndexModel<WorldDoc>(Builders<WorldDoc>.IndexKeys.Ascending(w => w.GroupId).Ascending(w => w.NameKey),
                new CreateIndexOptions { Unique = true }), cancellationToken: stop),
            Versions.Indexes.CreateManyAsync(
            [
                new(Builders<VersionDoc>.IndexKeys.Ascending(v => v.WorldId)),
                new(Builders<VersionDoc>.IndexKeys.Ascending(v => v.GroupId)),
                new(Builders<VersionDoc>.IndexKeys.Ascending(v => v.TouchedAt)),
            ], stop),
            // These cover the queries that must not read the 4 MB of data of every chunk.
            Chunks.Indexes.CreateManyAsync(
            [
                new(Builders<ChunkDoc>.IndexKeys.Ascending(c => c.GroupId).Ascending(c => c.Hash).Ascending(c => c.Size)),
                new(Builders<ChunkDoc>.IndexKeys.Ascending(c => c.TouchedAt).Ascending(c => c.GroupId).Ascending(c => c.Hash)),
            ], stop));
    }

    public async Task<List<string>> MembersOfAnyCrew(CancellationToken stop) =>
        await (await Groups.DistinctAsync<string>("Members.SteamId", Builders<GroupDoc>.Filter.Empty, cancellationToken: stop)).ToListAsync(stop);

    public async Task<long> CountChunks(CancellationToken stop)
    {
        await db.RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1), cancellationToken: stop);
        return await Chunks.EstimatedDocumentCountAsync(cancellationToken: stop);
    }
}

static class DatabaseErrors
{
    public static bool IsDuplicateKey(this MongoException e) =>
        e is MongoWriteException { WriteError.Category: ServerErrorCategory.DuplicateKey };
}

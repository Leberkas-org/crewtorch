using Testcontainers.MongoDb;

namespace Crewtorch.Server.Tests;

/// <summary>One MongoDB for all test classes. Every test server uses its own database in it.</summary>
public sealed class Mongo : IAsyncLifetime
{
    public const string Image = "mongo:8";

    // Testcontainers removes it when the test process ends.
    static readonly Lazy<Task<MongoDbContainer>> Shared = new(async () =>
    {
        var container = new MongoDbBuilder(Image).Build();
        await container.StartAsync();
        return container;
    });

    public string ConnectionString { get; private set; } = "";
    public async Task InitializeAsync() => ConnectionString = (await Shared.Value).GetConnectionString();
    public Task DisposeAsync() => Task.CompletedTask;
}

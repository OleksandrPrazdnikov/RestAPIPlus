using MongoDB.Driver;

namespace RestAPIPlus.Tests;

/// <summary>
/// A MongoDB database of its own for a test, dropped when the test is done. Needs the container of docker-compose.yml
/// (<c>docker compose up -d --wait cart-mongo</c>) or another replica set in CART_TEST_SERVER (connection string without a database).
/// </summary>
public sealed class TempDatabase : IDisposable
{
    private const string DefaultServer = "mongodb://127.0.0.1:27017/?directConnection=true&serverSelectionTimeoutMS=5000";

    private readonly string _name = $"CartService_Tests_{Guid.NewGuid():N}";

    public TempDatabase() =>
        ConnectionString = new MongoUrlBuilder(Environment.GetEnvironmentVariable("CART_TEST_SERVER") ?? DefaultServer)
        {
            DatabaseName = _name,
        }.ToString();

    public string ConnectionString { get; }

    public void Dispose()
    {
        using var client = new MongoClient(ConnectionString);
        client.DropDatabase(_name);
    }
}

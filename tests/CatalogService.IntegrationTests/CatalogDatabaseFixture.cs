using CatalogService.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CatalogService.IntegrationTests;

/// <summary>
/// Creates a throw-away SQL Server database by running the real migrations and drops it afterwards.
/// Point CATALOG_TEST_SERVER at another server (connection string without a database) to avoid LocalDB.
/// </summary>
public sealed class CatalogDatabaseFixture : IAsyncLifetime
{
    private const string DefaultServer = "Data Source=(localdb)\\MSSQLLocalDB;Integrated Security=True;";

    public CatalogDatabaseFixture()
    {
        var server = Environment.GetEnvironmentVariable("CATALOG_TEST_SERVER") ?? DefaultServer;
        ConnectionString = new SqlConnectionStringBuilder(server)
        {
            InitialCatalog = $"CatalogService_Tests_{Guid.NewGuid():N}",
        }.ConnectionString;
    }

    public string ConnectionString { get; }

    /// <summary>Each call returns a fresh context, so reads never see entities cached by a previous write.</summary>
    public CatalogDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<CatalogDbContext>().UseSqlServer(ConnectionString).Options);

    public async Task InitializeAsync()
    {
        await using var context = CreateContext();
        await context.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var context = CreateContext();
        await context.Database.EnsureDeletedAsync();
    }
}

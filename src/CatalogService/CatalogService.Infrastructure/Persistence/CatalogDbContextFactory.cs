using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CatalogService.Infrastructure.Persistence;

/// <summary>Lets <c>dotnet ef</c> create the context without a host project. Override the target with CATALOG_CONNECTION_STRING.</summary>
internal sealed class CatalogDbContextFactory : IDesignTimeDbContextFactory<CatalogDbContext>
{
    private const string DefaultConnectionString =
        "Data Source=(localdb)\\MSSQLLocalDB;Initial Catalog=CatalogService;Integrated Security=True;";

    public CatalogDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("CATALOG_CONNECTION_STRING") ?? DefaultConnectionString;
        var options = new DbContextOptionsBuilder<CatalogDbContext>().UseSqlServer(connectionString).Options;
        return new CatalogDbContext(options);
    }
}

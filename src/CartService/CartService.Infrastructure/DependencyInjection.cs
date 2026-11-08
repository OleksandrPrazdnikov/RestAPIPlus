using CartService.Application.Abstractions;
using CartService.Infrastructure.Persistence;
using LiteDB;
using Microsoft.Extensions.DependencyInjection;

namespace CartService.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the LiteDB backed repository. <paramref name="connectionString"/> is a LiteDB connection string,
    /// e.g. <c>Filename=cart.db</c>. The database is opened on first use and lives as long as the container.
    /// </summary>
    public static IServiceCollection AddCartInfrastructure(this IServiceCollection services, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        // Keys identify carts exactly as given: LiteDB compares strings ignoring case unless told otherwise.
        // The collation is fixed when the database file is created.
        services.AddSingleton<ILiteDatabase>(_ => new LiteDatabase(
            new ConnectionString(connectionString) { Collation = Collation.Binary }));
        services.AddSingleton<ICartRepository, CartRepository>();
        return services;
    }
}

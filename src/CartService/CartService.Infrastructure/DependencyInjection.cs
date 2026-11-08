using CartService.Application.Abstractions;
using CartService.Infrastructure.Catalog;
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
    /// <param name="services">The service collection.</param>
    /// <param name="connectionString">LiteDB connection string.</param>
    /// <param name="catalogBaseUrl">
    /// Base address of the Catalog Service. When given, items are checked against the catalog and take their
    /// name, price and image from it; when <see langword="null"/>, the cart trusts what the client sends.
    /// </param>
    public static IServiceCollection AddCartInfrastructure(this IServiceCollection services, string connectionString, Uri? catalogBaseUrl = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        // Keys identify carts exactly as given: LiteDB compares strings ignoring case unless told otherwise.
        // The collation is fixed when the database file is created.
        services.AddSingleton<ILiteDatabase>(_ => new LiteDatabase(
            new ConnectionString(connectionString) { Collation = Collation.Binary }));
        services.AddSingleton<ICartRepository, CartRepository>();

        if (catalogBaseUrl is not null)
        {
            services.AddHttpClient<ICatalogClient, HttpCatalogClient>(http =>
            {
                http.BaseAddress = catalogBaseUrl;
                http.Timeout = TimeSpan.FromSeconds(5);
            });
        }

        return services;
    }
}

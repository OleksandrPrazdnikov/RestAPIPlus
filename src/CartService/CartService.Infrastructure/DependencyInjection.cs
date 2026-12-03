using CartService.Application.Abstractions;
using CartService.Infrastructure.Catalog;
using CartService.Infrastructure.Messaging;
using CartService.Infrastructure.Persistence;
using CatalogService.Contracts;
using LiteDB;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shop.BuildingBlocks;
using Shop.Messaging.AzureServiceBus;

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
    /// <param name="configureCatalogClient">Extra setup of the catalog's HTTP client, such as passing the caller's access token on.</param>
    public static IServiceCollection AddCartInfrastructure(
        this IServiceCollection services,
        string connectionString,
        Uri? catalogBaseUrl = null,
        Action<IHttpClientBuilder>? configureCatalogClient = null)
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
            var catalogClient = services.AddHttpClient<ICatalogClient, HttpCatalogClient>(http =>
            {
                http.BaseAddress = catalogBaseUrl;
                http.Timeout = TimeSpan.FromSeconds(5);
            });
            configureCatalogClient?.Invoke(catalogClient);
        }

        return services;
    }

    /// <summary>
    /// Listens to catalog changes (<see cref="ProductUpdated"/>) and updates the carts that hold the product.
    /// With <c>Messaging:Transport</c> = <c>AzureServiceBus</c> a hosted listener reads the subscription in
    /// <c>Messaging:AzureServiceBus:SubscriptionName</c> of the catalog topic; with <c>InProcess</c> (default) nothing
    /// is received, which keeps the service runnable without a broker.
    /// </summary>
    public static IServiceCollection AddCartIntegrationEvents(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddShopMessaging(configuration, typeof(ProductUpdated).Assembly);
        services.AddScoped<IIntegrationEventConsumer<ProductUpdated>, ProductUpdatedConsumer>();
        return services;
    }
}

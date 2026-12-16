using CartService.Application.Abstractions;
using CartService.Infrastructure.Catalog;
using CartService.Infrastructure.Messaging;
using CartService.Infrastructure.Persistence;
using CatalogService.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;
using Shop.BuildingBlocks;
using Shop.Messaging.AzureServiceBus;

namespace CartService.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the MongoDB backed repository. <paramref name="connectionString"/> is a MongoDB connection string that
    /// names the database, e.g. <c>mongodb://127.0.0.1:27017/CartService?directConnection=true</c>. The server has to be a
    /// replica set (one node is enough), because catalog changes use a transaction. It is contacted on first use.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="connectionString">MongoDB connection string with a database name.</param>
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

        var url = MongoUrl.Create(connectionString);
        if (string.IsNullOrEmpty(url.DatabaseName))
        {
            throw new ArgumentException("The connection string has to name the database, e.g. mongodb://127.0.0.1:27017/CartService.", nameof(connectionString));
        }

        // The client pools its connections, so there is one per process.
        services.AddSingleton<IMongoClient>(_ => new MongoClient(url));
        services.AddSingleton(provider => provider.GetRequiredService<IMongoClient>().GetDatabase(url.DatabaseName));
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

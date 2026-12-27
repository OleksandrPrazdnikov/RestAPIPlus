using CatalogService.Application.Abstractions;
using CatalogService.Contracts;
using CatalogService.Infrastructure.Messaging;
using CatalogService.Infrastructure.Persistence;
using CatalogService.Infrastructure.Persistence.Outbox;
using CatalogService.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shop.BuildingBlocks;
using Shop.BuildingBlocks.Outbox;
using Shop.Messaging.AzureServiceBus;

namespace CatalogService.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Registers the SQL Server backed repositories; the database lives wherever <paramref name="connectionString"/> points.</summary>
    public static IServiceCollection AddCatalogInfrastructure(this IServiceCollection services, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        // The factory also registers CatalogDbContext itself as a scoped service (repositories, migrations).
        // The GraphQL API reads through the factory: resolvers that run in parallel each get a context of their own.
        services.AddDbContextFactory<CatalogDbContext>(
            (provider, options) =>
            {
                options.UseSqlServer(connectionString);

                // Present only when integration events are on (AddCatalogIntegrationEvents).
                if (provider.GetService<OutboxDispatchInterceptor>() is { } interceptor)
                {
                    options.AddInterceptors(interceptor);
                }
            },
            ServiceLifetime.Scoped);
        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<IProductRepository, ProductRepository>();
        return services;
    }

    /// <summary>Creates the database when it does not exist and applies the pending migrations.</summary>
    public static async Task MigrateCatalogDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);

        var scope = services.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var context = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Publishes catalog changes (<see cref="ProductUpdated"/>) to other services through a transactional outbox:
    /// the event is stored with the product, published right after the commit and retried by a background relay.
    /// The transport comes from <c>Messaging:Transport</c>: <c>AzureServiceBus</c> sends to the topic in
    /// <c>Messaging:AzureServiceBus:TopicName</c>; <c>InProcess</c> (default) keeps the events inside the process,
    /// where nobody listens, so the service also runs without a broker.
    /// </summary>
    public static IServiceCollection AddCatalogIntegrationEvents(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var eventAssembly = typeof(ProductUpdated).Assembly;
        services.TryAddSingleton(CatalogIntegrationEvents.Registry);
        services.AddShopMessaging(configuration, eventAssembly);
        services.AddInProcessEventBus();
        services.AddOutbox(configuration, eventAssembly);

        services.AddSingleton<CatalogOutboxStore>();
        services.AddSingleton<IOutboxStore>(provider => provider.GetRequiredService<CatalogOutboxStore>());
        services.AddSingleton<OutboxDispatchInterceptor>();
        return services;
    }
}

using CatalogService.Contracts;
using Shop.BuildingBlocks;

namespace CatalogService.Infrastructure.Messaging;

/// <summary>Integration events the Catalog Service publishes; their names travel in the message <c>Subject</c>.</summary>
public static class CatalogIntegrationEvents
{
    public static IntegrationEventTypeRegistry Registry { get; } =
        IntegrationEventTypeRegistry.FromAssemblies(typeof(ProductUpdated).Assembly);
}

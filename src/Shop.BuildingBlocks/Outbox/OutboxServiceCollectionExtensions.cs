using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Shop.BuildingBlocks.Outbox;

public static class OutboxServiceCollectionExtensions
{
    /// <summary>
    /// Registers the outbox dispatcher and the background relay. Modules add their own <see cref="IOutboxStore"/>.
    /// </summary>
    /// <param name="services">The service collection to add the outbox services to.</param>
    /// <param name="configuration">Application configuration with the outbox options.</param>
    /// <param name="eventAssemblies">Assemblies that declare the integration events (Shop.Contracts).</param>
    public static IServiceCollection AddOutbox(this IServiceCollection services, IConfiguration configuration, params Assembly[] eventAssemblies)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<OutboxOptions>()
            .Bind(configuration.GetSection(OutboxOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(IntegrationEventTypeRegistry.FromAssemblies(eventAssemblies));
        services.AddSingleton<OutboxDispatcher>();
        services.AddHostedService<OutboxRelayService>();
        return services;
    }
}

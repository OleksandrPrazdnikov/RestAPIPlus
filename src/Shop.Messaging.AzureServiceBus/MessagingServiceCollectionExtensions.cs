using System.Reflection;
using Azure.Identity;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Shop.BuildingBlocks;

namespace Shop.Messaging.AzureServiceBus;

/// <summary>Values accepted by the <c>Messaging:Transport</c> setting.</summary>
public static class MessagingTransports
{
    public const string ConfigurationKey = "Messaging:Transport";

    /// <summary>Default: events are dispatched synchronously inside the process, no broker needed.</summary>
    public const string InProcess = "InProcess";

    /// <summary>Events go through an Azure Service Bus topic (or the local emulator).</summary>
    public const string AzureServiceBus = "AzureServiceBus";
}

public static class MessagingServiceCollectionExtensions
{
    /// <summary>
    /// Chooses the event transport from <c>Messaging:Transport</c>. <see cref="MessagingTransports.InProcess"/>
    /// keeps the bus registered by <c>AddBuildingBlocks</c>; <see cref="MessagingTransports.AzureServiceBus"/>
    /// replaces it with the Service Bus publisher and starts the hosted consumer.
    /// </summary>
    /// <param name="services">The service collection to add the messaging services to.</param>
    /// <param name="configuration">Application configuration with the <c>Messaging</c> section.</param>
    /// <param name="eventAssemblies">Assemblies that declare the integration events (Shop.Contracts).</param>
    public static IServiceCollection AddShopMessaging(this IServiceCollection services, IConfiguration configuration, params Assembly[] eventAssemblies)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var transport = configuration[MessagingTransports.ConfigurationKey];
        if (string.IsNullOrEmpty(transport) || string.Equals(transport, MessagingTransports.InProcess, StringComparison.OrdinalIgnoreCase))
        {
            return services;
        }

        if (string.Equals(transport, MessagingTransports.AzureServiceBus, StringComparison.OrdinalIgnoreCase))
        {
            return services.AddAzureServiceBusMessaging(configuration.GetSection(AzureServiceBusOptions.SectionName), eventAssemblies);
        }

        throw new InvalidOperationException(
            $"Unknown {MessagingTransports.ConfigurationKey} '{transport}'. Use '{MessagingTransports.InProcess}' or '{MessagingTransports.AzureServiceBus}'.");
    }

    public static IServiceCollection AddAzureServiceBusMessaging(this IServiceCollection services, IConfiguration section, params Assembly[] eventAssemblies)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(section);

        services.AddOptions<AzureServiceBusOptions>()
            .Bind(section)
            .ValidateDataAnnotations()
            .Validate(
                o => !string.IsNullOrWhiteSpace(o.ConnectionString) || !string.IsNullOrWhiteSpace(o.FullyQualifiedNamespace),
                $"Set {AzureServiceBusOptions.SectionName}:ConnectionString (emulator, user-secrets) or {AzureServiceBusOptions.SectionName}:FullyQualifiedNamespace (Azure, managed identity).")
            .ValidateOnStart();

        services.TryAddSingleton(IntegrationEventTypeRegistry.FromAssemblies(eventAssemblies));
        services.AddSingleton<IntegrationEventSerializer>();
        services.AddSingleton<IntegrationEventDispatcher>();

        services.AddSingleton(sp =>
        {
            var options = sp.GetRequiredService<IOptions<AzureServiceBusOptions>>().Value;
            return string.IsNullOrWhiteSpace(options.ConnectionString)
                ? new ServiceBusClient(options.FullyQualifiedNamespace, new DefaultAzureCredential())
                : new ServiceBusClient(options.ConnectionString);
        });
        services.AddSingleton(sp => sp.GetRequiredService<ServiceBusClient>()
            .CreateSender(sp.GetRequiredService<IOptions<AzureServiceBusOptions>>().Value.TopicName));

        services.RemoveAll<IEventBus>();
        services.AddSingleton<IEventBus, AzureServiceBusEventBus>();

        if (section.GetValue(nameof(AzureServiceBusOptions.EnableConsumer), defaultValue: true))
        {
            services.AddHostedService<AzureServiceBusConsumer>();
        }

        return services;
    }
}

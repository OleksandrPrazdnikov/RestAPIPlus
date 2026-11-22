using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Shop.BuildingBlocks;
using Shop.Contracts;
using Shop.Messaging.AzureServiceBus;

namespace Shop.Messaging.Tests;

public sealed class RegistrationTests
{
    // Public, well-known key of the local emulator; nothing is contacted because no message is sent.
    private const string EmulatorConnectionString =
        "Endpoint=sb://localhost;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;";

    [Theory]
    [InlineData(null)]
    [InlineData("InProcess")]
    public void In_process_transport_keeps_the_default_bus(string? transport)
    {
        using var provider = Build(new() { ["Messaging:Transport"] = transport });

        Assert.Equal("InProcessEventBus", provider.GetRequiredService<IEventBus>().GetType().Name);
        Assert.Empty(provider.GetServices<IHostedService>());
    }

    [Fact]
    public async Task Azure_service_bus_transport_replaces_the_bus_and_adds_the_consumer()
    {
        await using var provider = Build(new()
        {
            ["Messaging:Transport"] = "AzureServiceBus",
            ["Messaging:AzureServiceBus:ConnectionString"] = EmulatorConnectionString,
            ["Messaging:AzureServiceBus:TopicName"] = "orders",
        });

        Assert.IsType<AzureServiceBusEventBus>(provider.GetRequiredService<IEventBus>());
        Assert.IsType<AzureServiceBusConsumer>(Assert.Single(provider.GetServices<IHostedService>()));
        Assert.Equal("orders", provider.GetRequiredService<IOptions<AzureServiceBusOptions>>().Value.TopicName);
    }

    [Fact]
    public async Task Consumer_can_be_switched_off_for_a_publisher_only_host()
    {
        await using var provider = Build(new()
        {
            ["Messaging:Transport"] = "AzureServiceBus",
            ["Messaging:AzureServiceBus:ConnectionString"] = EmulatorConnectionString,
            ["Messaging:AzureServiceBus:EnableConsumer"] = "false",
        });

        Assert.IsType<AzureServiceBusEventBus>(provider.GetRequiredService<IEventBus>());
        Assert.Empty(provider.GetServices<IHostedService>());
    }

    [Fact]
    public async Task Missing_connection_settings_fail_options_validation()
    {
        await using var provider = Build(new() { ["Messaging:Transport"] = "AzureServiceBus" });

        var error = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<AzureServiceBusOptions>>().Value);
        Assert.Contains("ConnectionString", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unknown_transport_is_rejected()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Build(new() { ["Messaging:Transport"] = "Kafka" }));
        Assert.Contains("Kafka", error.Message, StringComparison.Ordinal);
    }

    private static ServiceProvider Build(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddBuildingBlocks();
        services.AddShopMessaging(configuration, typeof(OrderPlaced).Assembly);
        return services.BuildServiceProvider();
    }
}

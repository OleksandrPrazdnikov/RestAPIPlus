using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shop.BuildingBlocks;
using Shop.Contracts;
using Shop.Messaging.AzureServiceBus;

namespace Shop.Messaging.Tests;

public sealed class PublishAndConsumeTests
{
    private readonly IntegrationEventSerializer _serializer = new(IntegrationEventTypeRegistry.FromAssemblies(typeof(OrderPlaced).Assembly));
    private readonly RecordingConsumer _consumer = new();
    private readonly SecondOrderPlacedConsumer _second = new();
    private readonly ServiceBusReceiver _receiver = Substitute.For<ServiceBusReceiver>();

    [Fact]
    public async Task Publisher_sends_the_serialized_event_to_the_topic()
    {
        var sender = Substitute.For<ServiceBusSender>();
        sender.EntityPath.Returns("shop-events");
        var bus = new AzureServiceBusEventBus(sender, _serializer, NullLogger<AzureServiceBusEventBus>.Instance);
        var confirmed = new OrderConfirmed(Guid.NewGuid(), "alice", "Kyiv", 10m);

        await bus.PublishAsync(confirmed);

        await sender.Received(1).SendMessageAsync(
            Arg.Is<ServiceBusMessage>(m => m.Subject == "OrderConfirmed" && m.MessageId == confirmed.EventId.ToString()),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Dispatcher_calls_every_consumer_of_the_event_type()
    {
        var dispatcher = new IntegrationEventDispatcher(BuildServices().GetRequiredService<IServiceScopeFactory>());

        var handled = await dispatcher.DispatchAsync(new OrderPlaced(Guid.NewGuid(), "alice", [], 0m), CancellationToken.None);

        Assert.Equal(2, handled);
        Assert.IsType<OrderPlaced>(Assert.Single(_consumer.Received));
        Assert.Equal(1, _second.Calls);
    }

    [Fact]
    public async Task Event_without_consumers_is_handled_by_nobody()
    {
        var dispatcher = new IntegrationEventDispatcher(BuildServices().GetRequiredService<IServiceScopeFactory>());

        Assert.Equal(0, await dispatcher.DispatchAsync(new StockReserved(Guid.NewGuid()), CancellationToken.None));
    }

    [Fact]
    public async Task Consumer_completes_a_handled_message()
    {
        var cancelled = new OrderCancelled(Guid.NewGuid(), "Rejected");
        var message = IntegrationEventSerializerTests.Receive(_serializer.Serialize(cancelled));

        await CreateConsumer().ProcessMessageAsync(new ProcessMessageEventArgs(message, _receiver, CancellationToken.None));

        Assert.Equal(cancelled, Assert.Single(_consumer.Received));
        await _receiver.Received(1).CompleteMessageAsync(message, Arg.Any<CancellationToken>());
        await _receiver.DidNotReceiveWithAnyArgs().AbandonMessageAsync(default!, default, default);
    }

    [Fact]
    public async Task Consumer_abandons_the_message_when_a_handler_fails_so_it_is_redelivered()
    {
        _consumer.FailWith = new InvalidOperationException("database is down");
        var message = IntegrationEventSerializerTests.Receive(_serializer.Serialize(new OrderCancelled(Guid.NewGuid(), "x")));

        await CreateConsumer().ProcessMessageAsync(new ProcessMessageEventArgs(message, _receiver, CancellationToken.None));

        await _receiver.Received(1).AbandonMessageAsync(message, Arg.Any<IDictionary<string, object>>(), Arg.Any<CancellationToken>());
        await _receiver.DidNotReceiveWithAnyArgs().CompleteMessageAsync(default!, default);
    }

    [Fact]
    public async Task Consumer_dead_letters_a_message_it_can_never_handle()
    {
        var message = ServiceBusModelFactory.ServiceBusReceivedMessage(body: BinaryData.FromString("{}"), messageId: "m1", subject: "PaymentCaptured");

        await CreateConsumer().ProcessMessageAsync(new ProcessMessageEventArgs(message, _receiver, CancellationToken.None));

        await _receiver.Received(1).DeadLetterMessageAsync(
            message, AzureServiceBusConsumer.InvalidEventReason, Arg.Is<string>(s => s.Contains("PaymentCaptured")), Arg.Any<CancellationToken>());
        Assert.Empty(_consumer.Received);
    }

    private ServiceProvider BuildServices()
    {
        var services = new ServiceCollection();
        services.AddSingleton<Shop.BuildingBlocks.IIntegrationEventConsumer<OrderPlaced>>(_consumer);
        services.AddSingleton<Shop.BuildingBlocks.IIntegrationEventConsumer<OrderCancelled>>(_consumer);
        services.AddScoped<Shop.BuildingBlocks.IIntegrationEventConsumer<OrderPlaced>>(_ => _second);
        return services.BuildServiceProvider();
    }

    private AzureServiceBusConsumer CreateConsumer() => new(
        Substitute.For<ServiceBusClient>(),
        Options.Create(new AzureServiceBusOptions()),
        _serializer,
        new IntegrationEventDispatcher(BuildServices().GetRequiredService<IServiceScopeFactory>()),
        NullLogger<AzureServiceBusConsumer>.Instance);
}

using Azure.Messaging.ServiceBus;
using Shop.BuildingBlocks;
using Shop.Contracts;
using Shop.Messaging.AzureServiceBus;

namespace Shop.Messaging.Tests;

public sealed class IntegrationEventTypeRegistryTests
{
    [Fact]
    public void Registers_every_event_from_contracts()
    {
        var registry = IntegrationEventTypeRegistry.FromAssemblies(typeof(OrderPlaced).Assembly);

        Assert.Contains(typeof(OrderPlaced), registry.EventTypes);
        Assert.Contains(typeof(ShipmentDelivered), registry.EventTypes);
        Assert.DoesNotContain(typeof(OrderLine), registry.EventTypes);
        Assert.Equal("OrderPlaced", registry.GetName(typeof(OrderPlaced)));
        Assert.True(registry.TryGetType("StockReserved", out var type));
        Assert.Equal(typeof(StockReserved), type);
    }

    [Fact]
    public void Unknown_names_and_types_are_rejected()
    {
        var registry = new IntegrationEventTypeRegistry([typeof(OrderPlaced)]);

        Assert.False(registry.TryGetType("OrderConfirmed", out _));
        Assert.False(registry.TryGetType(null, out _));
        Assert.Throws<InvalidOperationException>(() => registry.GetName(typeof(OrderConfirmed)));
    }

    [Fact]
    public void Types_that_are_not_events_or_share_a_name_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => new IntegrationEventTypeRegistry([typeof(string)]));
        Assert.Throws<ArgumentException>(() => new IntegrationEventTypeRegistry([typeof(OrderPlaced), typeof(Duplicate.OrderPlaced)]));
    }
}

public sealed class IntegrationEventSerializerTests
{
    private readonly IntegrationEventSerializer _serializer = new(IntegrationEventTypeRegistry.FromAssemblies(typeof(OrderPlaced).Assembly));

    [Fact]
    public void Message_carries_event_name_id_and_json_body()
    {
        var placed = new OrderPlaced(Guid.NewGuid(), "alice", [new OrderLine(Guid.NewGuid(), 2)], 25m);

        var message = _serializer.Serialize(placed);

        Assert.Equal("OrderPlaced", message.Subject);
        Assert.Equal(placed.EventId.ToString(), message.MessageId);
        Assert.Equal("application/json", message.ContentType);
        Assert.Equal("OrderPlaced", message.ApplicationProperties[IntegrationEventSerializer.EventTypeProperty]);
        Assert.Contains("\"customerId\":\"alice\"", message.Body.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Event_survives_a_round_trip_through_the_broker()
    {
        var placed = new OrderPlaced(Guid.NewGuid(), "alice", [new OrderLine(Guid.NewGuid(), 2), new OrderLine(Guid.NewGuid(), 1)], 37.5m);

        var received = Receive(_serializer.Serialize(placed));

        Assert.True(_serializer.TryDeserialize(received, out var integrationEvent, out _));
        var result = Assert.IsType<OrderPlaced>(integrationEvent);
        Assert.Equal(placed.EventId, result.EventId);
        Assert.Equal(placed.OccurredAt, result.OccurredAt);
        Assert.Equal(placed.OrderId, result.OrderId);
        Assert.Equal(placed.Total, result.Total);
        Assert.Equal(placed.Lines, result.Lines);
    }

    [Fact]
    public void Event_type_falls_back_to_the_application_property()
    {
        var reserved = new StockReserved(Guid.NewGuid());
        var received = ServiceBusModelFactory.ServiceBusReceivedMessage(
            body: _serializer.Serialize(reserved).Body,
            properties: new Dictionary<string, object> { [IntegrationEventSerializer.EventTypeProperty] = "StockReserved" });

        Assert.True(_serializer.TryDeserialize(received, out var integrationEvent, out _));
        Assert.Equal(reserved.OrderId, Assert.IsType<StockReserved>(integrationEvent).OrderId);
    }

    [Fact]
    public void Unknown_event_type_is_reported()
    {
        var received = ServiceBusModelFactory.ServiceBusReceivedMessage(body: BinaryData.FromString("{}"), subject: "PaymentCaptured");

        Assert.False(_serializer.TryDeserialize(received, out _, out var error));
        Assert.Contains("PaymentCaptured", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Broken_body_is_reported()
    {
        var received = ServiceBusModelFactory.ServiceBusReceivedMessage(body: BinaryData.FromString("not json"), subject: "OrderPlaced");

        Assert.False(_serializer.TryDeserialize(received, out _, out var error));
        Assert.Contains("OrderPlaced", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Unregistered_event_cannot_be_published()
    {
        var serializer = new IntegrationEventSerializer(new IntegrationEventTypeRegistry([typeof(OrderPlaced)]));

        Assert.Throws<InvalidOperationException>(() => serializer.Serialize(new StockReserved(Guid.NewGuid())));
    }

    internal static ServiceBusReceivedMessage Receive(ServiceBusMessage sent, int deliveryCount = 1) =>
        ServiceBusModelFactory.ServiceBusReceivedMessage(
            body: sent.Body,
            messageId: sent.MessageId,
            subject: sent.Subject,
            contentType: sent.ContentType,
            properties: sent.ApplicationProperties,
            deliveryCount: deliveryCount);
}

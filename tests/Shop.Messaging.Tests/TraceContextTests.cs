using System.Diagnostics;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shop.BuildingBlocks;
using Shop.Contracts;
using Shop.Messaging.AzureServiceBus;

namespace Shop.Messaging.Tests;

/// <summary>W3C trace context travels with every message, so publisher and consumer spans are one trace.</summary>
public sealed class TraceContextTests : IDisposable
{
    private readonly IntegrationEventSerializer _serializer = new(IntegrationEventTypeRegistry.FromAssemblies(typeof(OrderPlaced).Assembly));
    private readonly List<Activity> _stopped = [];
    private readonly ActivityListener _listener;

    public TraceContextTests()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == MessagingDiagnostics.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                lock (_stopped)
                {
                    _stopped.Add(activity);
                }
            },
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public void Dispose() => _listener.Dispose();

    [Fact]
    public async Task Publisher_writes_the_trace_context_and_the_trace_id_as_correlation_id()
    {
        var sender = Substitute.For<ServiceBusSender>();
        sender.EntityPath.Returns("catalog-events");
        ServiceBusMessage? sent = null;
        await sender.SendMessageAsync(Arg.Do<ServiceBusMessage>(m => sent = m), Arg.Any<CancellationToken>());
        var bus = new AzureServiceBusEventBus(sender, _serializer, NullLogger<AzureServiceBusEventBus>.Instance);

        using var request = new Activity("PUT /api/v1/products/1").SetIdFormat(ActivityIdFormat.W3C).Start();
        await bus.PublishAsync(new OrderConfirmed(Guid.NewGuid(), "alice", "Kyiv", 10m));

        Assert.NotNull(sent);
        var parent = MessagingDiagnostics.Extract(sent.ApplicationProperties.AsReadOnly());
        Assert.Equal(request.TraceId, parent.TraceId);
        Assert.Equal(sent.ApplicationProperties[MessagingDiagnostics.TraceParentProperty], sent.ApplicationProperties[MessagingDiagnostics.DiagnosticIdProperty]);
        Assert.Equal(request.TraceId.ToHexString(), sent.CorrelationId);

        // The parent in the message is the producer span, itself a child of the request.
        var producer = Assert.Single(Stopped(request.TraceId), a => a.Kind == ActivityKind.Producer);
        Assert.Equal(producer.SpanId, parent.SpanId);
        Assert.Equal(request.SpanId, producer.ParentSpanId);
    }

    [Fact]
    public async Task Consumer_continues_the_trace_the_message_carries()
    {
        var traceId = ActivityTraceId.CreateRandom();
        var publisherSpanId = ActivitySpanId.CreateRandom();
        var sent = _serializer.Serialize(new OrderCancelled(Guid.NewGuid(), "x"));
        sent.ApplicationProperties[MessagingDiagnostics.TraceParentProperty] = $"00-{traceId}-{publisherSpanId}-01";
        var message = IntegrationEventSerializerTests.Receive(sent);

        await CreateConsumer().ProcessMessageAsync(new ProcessMessageEventArgs(message, Substitute.For<ServiceBusReceiver>(), CancellationToken.None));

        var consumer = Assert.Single(Stopped(traceId), a => a.Kind == ActivityKind.Consumer);
        Assert.Equal(publisherSpanId, consumer.ParentSpanId);
        Assert.Equal(message.MessageId, consumer.GetTagItem("messaging.message.id"));
    }

    [Fact]
    public async Task Consumer_reads_the_diagnostic_id_of_the_azure_sdk_too()
    {
        var traceId = ActivityTraceId.CreateRandom();
        var publisherSpanId = ActivitySpanId.CreateRandom();
        var sent = _serializer.Serialize(new OrderCancelled(Guid.NewGuid(), "x"));
        sent.ApplicationProperties[MessagingDiagnostics.DiagnosticIdProperty] = $"00-{traceId}-{publisherSpanId}-01";

        await CreateConsumer().ProcessMessageAsync(new ProcessMessageEventArgs(
            IntegrationEventSerializerTests.Receive(sent), Substitute.For<ServiceBusReceiver>(), CancellationToken.None));

        Assert.Equal(publisherSpanId, Assert.Single(Stopped(traceId), a => a.Kind == ActivityKind.Consumer).ParentSpanId);
    }

    private List<Activity> Stopped(ActivityTraceId traceId)
    {
        lock (_stopped)
        {
            return [.. _stopped.Where(a => a.TraceId == traceId)];
        }
    }

    private AzureServiceBusConsumer CreateConsumer()
    {
        var services = new ServiceCollection()
            .AddSingleton<IIntegrationEventConsumer<OrderCancelled>>(new RecordingConsumer())
            .BuildServiceProvider();
        return new AzureServiceBusConsumer(
            Substitute.For<ServiceBusClient>(),
            Options.Create(new AzureServiceBusOptions { TopicName = "catalog-events", SubscriptionName = "cart-service", RetryDelay = TimeSpan.Zero }),
            _serializer,
            new IntegrationEventDispatcher(services.GetRequiredService<IServiceScopeFactory>()),
            NullLogger<AzureServiceBusConsumer>.Instance);
    }
}

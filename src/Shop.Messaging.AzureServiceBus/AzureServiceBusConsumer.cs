using System.Diagnostics;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shop.BuildingBlocks;

namespace Shop.Messaging.AzureServiceBus;

/// <summary>
/// Hosted consumer: reads this service's subscription and hands every event to the module handlers.
/// <list type="bullet">
/// <item>handled: the message is completed;</item>
/// <item>a handler throws: after a back-off (<see cref="AzureServiceBusOptions.RetryDelay"/>, doubling per delivery) the message
/// is abandoned and redelivered; after <c>MaxDeliveryCount</c> attempts the broker dead-letters it;</item>
/// <item>unknown event type or broken body: dead-lettered at once, because a retry cannot fix it.</item>
/// </list>
/// Handlers are idempotent, so at-least-once delivery is safe.
/// <para>
/// Every message is handled in a span of kind Consumer whose parent is the publisher's span: the trace context comes from the
/// message (<c>traceparent</c> or <c>Diagnostic-Id</c>), so the request in the Catalog Service and the handling in the Cart
/// Service are one end-to-end transaction in Application Insights. MessageId, CorrelationId, EventType and DeliveryCount are
/// in the logging scope of everything the handlers log.
/// </para>
/// </summary>
internal sealed partial class AzureServiceBusConsumer(
    ServiceBusClient client,
    IOptions<AzureServiceBusOptions> options,
    IntegrationEventSerializer serializer,
    IntegrationEventDispatcher dispatcher,
    ILogger<AzureServiceBusConsumer> logger) : IHostedService, IAsyncDisposable
{
    public const string InvalidEventReason = "InvalidIntegrationEvent";

    private ServiceBusProcessor? _processor;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        _processor = client.CreateProcessor(settings.TopicName, settings.SubscriptionName, new ServiceBusProcessorOptions
        {
            AutoCompleteMessages = false,
            MaxConcurrentCalls = settings.MaxConcurrentCalls,
        });
        _processor.ProcessMessageAsync += ProcessMessageAsync;
        _processor.ProcessErrorAsync += ProcessErrorAsync;

        await _processor.StartProcessingAsync(cancellationToken).ConfigureAwait(false);
        LogStarted(logger, settings.TopicName, settings.SubscriptionName);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_processor is { IsProcessing: true })
        {
            await _processor.StopProcessingAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_processor is not null)
        {
            await _processor.DisposeAsync().ConfigureAwait(false);
        }
    }

    internal async Task ProcessMessageAsync(ProcessMessageEventArgs args)
    {
        var message = args.Message;
        using var activity = StartProcessActivity(message, options.Value);
        using var scope = MessageScope(logger, message.MessageId, message.CorrelationId, message.Subject, message.DeliveryCount);

        if (!serializer.TryDeserialize(message, out var integrationEvent, out var error))
        {
            activity?.SetStatus(ActivityStatusCode.Error, error);
            LogDeadLettered(logger, message.MessageId, error);
            await args.DeadLetterMessageAsync(message, InvalidEventReason, error, args.CancellationToken).ConfigureAwait(false);
            return;
        }

        try
        {
            var handled = await dispatcher.DispatchAsync(integrationEvent, args.CancellationToken).ConfigureAwait(false);
            await args.CompleteMessageAsync(message, args.CancellationToken).ConfigureAwait(false);
            LogHandled(logger, message.Subject, integrationEvent.EventId, handled);
        }
        catch (OperationCanceledException) when (args.CancellationToken.IsCancellationRequested)
        {
            // The host is stopping: the lock expires and the message is delivered again later.
            throw;
        }
#pragma warning disable CA1031 // Any handler failure must lead to a redelivery, not stop the processor.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            var delay = options.Value.GetRetryDelay(message.DeliveryCount);
            LogHandlerFailed(logger, ex, message.Subject, integrationEvent.EventId, message.DeliveryCount, delay);
            if (!await WaitBeforeRetryAsync(delay, args.CancellationToken).ConfigureAwait(false))
            {
                // The host is stopping: the lock expires and the message is delivered again later.
                return;
            }

            await args.AbandonMessageAsync(message, cancellationToken: args.CancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The span of one delivery. With Azure SDK tracing on, the processor has already started a span from the message's
    /// <c>Diagnostic-Id</c>, and this one becomes its child; otherwise the parent is taken from the message directly.
    /// </summary>
    internal static Activity? StartProcessActivity(ServiceBusReceivedMessage message, AzureServiceBusOptions settings)
    {
        var fromMessage = MessagingDiagnostics.Extract(message.ApplicationProperties);
        var current = Activity.Current;
        var parent = fromMessage != default && (current is null || current.TraceId != fromMessage.TraceId)
            ? fromMessage
            : default;

        var activity = MessagingDiagnostics.ActivitySource.StartActivity($"{settings.TopicName} process", ActivityKind.Consumer, parent);
        activity?.SetTag("messaging.system", "servicebus");
        activity?.SetTag("messaging.operation.type", "process");
        activity?.SetTag("messaging.destination.name", settings.TopicName);
        activity?.SetTag("messaging.destination.subscription.name", settings.SubscriptionName);
        activity?.SetTag("messaging.message.id", message.MessageId);
        activity?.SetTag("messaging.message.conversation_id", message.CorrelationId);
        activity?.SetTag("messaging.servicebus.message.delivery_count", message.DeliveryCount);
        activity?.SetTag("shop.event.type", message.Subject);
        return activity;
    }

    private static async Task<bool> WaitBeforeRetryAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        if (delay <= TimeSpan.Zero)
        {
            return true;
        }

        try
        {
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private Task ProcessErrorAsync(ProcessErrorEventArgs args)
    {
        LogProcessorError(logger, args.Exception, args.ErrorSource.ToString(), args.EntityPath);
        return Task.CompletedTask;
    }

    // Structured fields of every record logged while a message is handled (custom dimensions in Application Insights).
    private static readonly Func<ILogger, string, string?, string, int, IDisposable?> MessageScope =
        LoggerMessage.DefineScope<string, string?, string, int>(
            "Message {MessageId}, correlation {CorrelationId}, {EventType}, delivery {DeliveryCount}");

    [LoggerMessage(Level = LogLevel.Information, Message = "Listening to Service Bus topic {Topic}, subscription {Subscription}")]
    private static partial void LogStarted(ILogger logger, string topic, string subscription);

    [LoggerMessage(Level = LogLevel.Information, Message = "Handled {EventType} {EventId} by {ConsumerCount} consumer(s)")]
    private static partial void LogHandled(ILogger logger, string eventType, Guid eventId, int consumerCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Handling {EventType} {EventId} failed (delivery {DeliveryCount}); abandoning it for redelivery in {RetryDelay}")]
    private static partial void LogHandlerFailed(ILogger logger, Exception exception, string eventType, Guid eventId, int deliveryCount, TimeSpan retryDelay);

    [LoggerMessage(Level = LogLevel.Error, Message = "Message {MessageId} dead-lettered: {Reason}")]
    private static partial void LogDeadLettered(ILogger logger, string messageId, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Service Bus processor error in {ErrorSource} on {EntityPath}")]
    private static partial void LogProcessorError(ILogger logger, Exception exception, string errorSource, string entityPath);
}

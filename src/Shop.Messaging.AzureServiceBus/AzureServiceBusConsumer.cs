using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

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
        if (!serializer.TryDeserialize(message, out var integrationEvent, out var error))
        {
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

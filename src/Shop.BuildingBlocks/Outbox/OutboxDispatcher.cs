using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Shop.BuildingBlocks.Outbox;

/// <summary>
/// Publishes outbox messages through the configured transport (<see cref="IEventBus"/>: in-process or Azure Service Bus)
/// and records the result. It is called right after a commit, so events go out without delay, and by the background
/// <see cref="OutboxRelayService"/>, which picks up everything that was not published then (broker down, process crashed).
/// <list type="bullet">
/// <item>Messages of one store are published in the order they were written. A failure stops the round, so a later
/// event never overtakes an earlier one; the failed message is retried with exponential back-off.</item>
/// <item>Only one dispatch per store runs at a time.</item>
/// <item>Delivery is at least once: a crash after publishing and before <c>MarkProcessed</c> publishes the event again.
/// Handlers are idempotent and Service Bus drops the duplicate by <c>MessageId</c>.</item>
/// </list>
/// </summary>
public sealed partial class OutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    IntegrationEventTypeRegistry registry,
    IOptions<OutboxOptions> options,
    TimeProvider clock,
    ILogger<OutboxDispatcher> logger)
{
    // Stores being dispatched by the current async flow. With the in-process transport a handler may save
    // new outbox messages while its own event is being dispatched; the running loop picks them up.
    private static readonly AsyncLocal<ImmutableHashSet<IOutboxStore>?> ActiveStores = new();

    private readonly ConcurrentDictionary<IOutboxStore, SemaphoreSlim> _gates = new();

    private enum Outcome
    {
        Published,
        Retry,
        Poisoned,
    }

    /// <summary>Publishes the pending messages of the store, in order, up to the first one that has to wait for a retry.</summary>
    /// <returns>Number of messages published.</returns>
    public async Task<int> DispatchAsync(IOutboxStore store, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        var active = ActiveStores.Value ?? [];
        if (active.Contains(store))
        {
            return 0;
        }

        var gate = _gates.GetOrAdd(store, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        ActiveStores.Value = active.Add(store);
        try
        {
            return await DispatchDueAsync(store, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ActiveStores.Value = active;
            gate.Release();
        }
    }

    /// <summary>Same as <see cref="DispatchAsync"/>, but never throws: used right after a commit, where the relay will retry anyway.</summary>
    public async Task TryDispatchAsync(IOutboxStore store, CancellationToken cancellationToken)
    {
        try
        {
            await DispatchAsync(store, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The request was aborted; the relay publishes the messages.
        }
#pragma warning disable CA1031 // The state change is already committed; publishing is retried by the relay.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogDispatchFailed(logger, ex, store.Name);
        }
    }

    private async Task<int> DispatchDueAsync(IOutboxStore store, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var published = 0;
        while (true)
        {
            var pending = store.GetPending(settings.BatchSize);
            if (pending.Count == 0)
            {
                return published;
            }

            foreach (var message in pending)
            {
                if (message.NextAttemptAt > clock.GetUtcNow())
                {
                    // Waiting for a retry: later messages wait behind it to keep the order.
                    return published;
                }

                switch (await PublishAsync(store, message, settings, cancellationToken).ConfigureAwait(false))
                {
                    case Outcome.Published:
                        published++;
                        break;
                    case Outcome.Retry:
                        return published;
                }
            }
        }
    }

    private async Task<Outcome> PublishAsync(IOutboxStore store, OutboxMessage message, OutboxOptions settings, CancellationToken cancellationToken)
    {
        IIntegrationEvent integrationEvent;
        try
        {
            integrationEvent = message.ToEvent(registry);
        }
        catch (InvalidOperationException ex)
        {
            store.MarkFailed(message.EventId, message.Attempts + 1, ex.Message, clock.GetUtcNow(), poisoned: true);
            LogPoisoned(logger, ex, message.EventType, message.EventId, store.Name);
            return Outcome.Poisoned;
        }

        // The span of the publish belongs to the trace of the request that wrote the event, not to the relay's loop.
        using var activity = StartPublishActivity(store, message);
        try
        {
            var scope = scopeFactory.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                var bus = scope.ServiceProvider.GetRequiredService<IEventBus>();
                await bus.PublishAsRuntimeTypeAsync(integrationEvent, cancellationToken).ConfigureAwait(false);
            }

            store.MarkProcessed(message.EventId, clock.GetUtcNow());
            return Outcome.Published;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Any transport or handler failure means "try again later".
        catch (Exception ex)
#pragma warning restore CA1031
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            var attempts = message.Attempts + 1;
            var poisoned = attempts >= settings.MaxAttempts;
            var retryAt = clock.GetUtcNow() + settings.GetRetryDelay(attempts);
            store.MarkFailed(message.EventId, attempts, ex.Message, retryAt, poisoned);
            if (poisoned)
            {
                LogPoisoned(logger, ex, message.EventType, message.EventId, store.Name);
                return Outcome.Poisoned;
            }

            LogRetry(logger, ex, message.EventType, message.EventId, attempts, retryAt);
            return Outcome.Retry;
        }
    }

    private static Activity? StartPublishActivity(IOutboxStore store, OutboxMessage message)
    {
        var parent = MessagingDiagnostics.ParseParent(message.TraceParent, message.TraceState);
        var activity = MessagingDiagnostics.ActivitySource.StartActivity($"outbox publish {message.EventType}", ActivityKind.Internal, parent);
        activity?.SetTag("messaging.message.id", message.EventId.ToString());
        activity?.SetTag("shop.event.type", message.EventType);
        activity?.SetTag("shop.outbox.store", store.Name);
        activity?.SetTag("shop.outbox.attempt", message.Attempts + 1);
        return activity;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Publishing {EventType} {EventId} from the outbox failed (attempt {Attempts}); retry at {RetryAt}")]
    private static partial void LogRetry(ILogger logger, Exception exception, string eventType, Guid eventId, int attempts, DateTimeOffset retryAt);

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox message {EventType} {EventId} of {Store} is poisoned and will not be retried")]
    private static partial void LogPoisoned(ILogger logger, Exception exception, string eventType, Guid eventId, string store);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Dispatching the {Store} outbox after commit failed; the relay will retry")]
    private static partial void LogDispatchFailed(ILogger logger, Exception exception, string store);
}

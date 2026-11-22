using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Shop.BuildingBlocks.Outbox;

/// <summary>
/// Background relay: on start (recovery after a crash) and then every <see cref="OutboxOptions.PollingInterval"/>
/// publishes the due messages of every module outbox and deletes old processed ones.
/// </summary>
internal sealed partial class OutboxRelayService(
    IEnumerable<IOutboxStore> stores,
    OutboxDispatcher dispatcher,
    IOptions<OutboxOptions> options,
    TimeProvider clock,
    ILogger<OutboxRelayService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.PollingInterval, clock);
        do
        {
            foreach (var store in stores)
            {
                await RunOnceAsync(store, stoppingToken).ConfigureAwait(false);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    private async Task RunOnceAsync(IOutboxStore store, CancellationToken stoppingToken)
    {
        try
        {
            var published = await dispatcher.DispatchAsync(store, stoppingToken).ConfigureAwait(false);
            if (published > 0)
            {
                LogRelayed(logger, published, store.Name);
            }

            store.DeleteProcessedBefore(clock.GetUtcNow() - options.Value.RetainProcessedFor);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // One bad round must not stop the relay.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogRelayFailed(logger, ex, store.Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Outbox relay published {Count} message(s) of {Store}")]
    private static partial void LogRelayed(ILogger logger, int count, string store);

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox relay round for {Store} failed")]
    private static partial void LogRelayFailed(ILogger logger, Exception exception, string store);
}

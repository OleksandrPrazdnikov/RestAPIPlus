using System.ComponentModel.DataAnnotations;

namespace Shop.Messaging.AzureServiceBus;

/// <summary>
/// Settings of the Azure Service Bus transport, section <c>Messaging:AzureServiceBus</c>.
/// Either <see cref="ConnectionString"/> (local emulator, user-secrets) or
/// <see cref="FullyQualifiedNamespace"/> (Azure, managed identity through DefaultAzureCredential) must be set.
/// </summary>
public sealed class AzureServiceBusOptions
{
    public const string SectionName = "Messaging:AzureServiceBus";

    /// <summary>Connection string with a SAS key. Never commit a real one: use user-secrets or environment variables.</summary>
    public string? ConnectionString { get; set; }

    /// <summary>For example <c>shop-prod.servicebus.windows.net</c>; authentication goes through <c>DefaultAzureCredential</c>.</summary>
    public string? FullyQualifiedNamespace { get; set; }

    /// <summary>Topic every integration event is published to. The event type travels in the message <c>Subject</c>.</summary>
    [Required]
    public string TopicName { get; set; } = "shop-events";

    /// <summary>Subscription of this service on <see cref="TopicName"/>.</summary>
    [Required]
    public string SubscriptionName { get; set; } = "shop-api";

    /// <summary>
    /// How many messages are handled in parallel. 1 keeps the events of the modular monolith in order,
    /// which the in-memory stores of the modules rely on.
    /// </summary>
    [Range(1, 100)]
    public int MaxConcurrentCalls { get; set; } = 1;

    /// <summary>When false the host only publishes and does not start the hosted consumer.</summary>
    public bool EnableConsumer { get; set; } = true;

    /// <summary>
    /// How long the consumer waits before it abandons a message whose handler failed, so a transient fault
    /// (database locked, a dependency restarting) has time to clear before the redelivery. Doubles with every
    /// delivery up to <see cref="MaxRetryDelay"/>. The message stays locked meanwhile, so keep
    /// <see cref="MaxRetryDelay"/> well below the subscription's <c>LockDuration</c>. Zero abandons at once.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:00", "00:05:00")]
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(1);

    [Range(typeof(TimeSpan), "00:00:00", "00:05:00")]
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>Back-off before abandoning delivery number <paramref name="deliveryCount"/> (1 for the first delivery).</summary>
    public TimeSpan GetRetryDelay(int deliveryCount)
    {
        var factor = Math.Pow(2, Math.Clamp(deliveryCount - 1, 0, 20));
        return TimeSpan.FromTicks((long)Math.Min(RetryDelay.Ticks * factor, MaxRetryDelay.Ticks));
    }
}

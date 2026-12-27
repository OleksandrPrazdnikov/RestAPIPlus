using System.Diagnostics;

namespace Shop.BuildingBlocks;

/// <summary>
/// Trace context of integration events. An event carries the W3C trace context of the request that raised it
/// (<c>traceparent</c>/<c>tracestate</c> in the outbox row and in the application properties of the Service Bus message),
/// so the spans of the publisher and of every consumer belong to the trace of that request, across processes and retries.
/// </summary>
public static class MessagingDiagnostics
{
    /// <summary>Name of the <see cref="ActivitySource"/> of the messaging spans; observability subscribes to <c>Shop.*</c>.</summary>
    public const string ActivitySourceName = "Shop.Messaging";

    /// <summary>W3C <c>traceparent</c>: <c>00-{trace id}-{parent span id}-{flags}</c>.</summary>
    public const string TraceParentProperty = "traceparent";

    /// <summary>W3C <c>tracestate</c>, vendor data that goes with <see cref="TraceParentProperty"/>.</summary>
    public const string TraceStateProperty = "tracestate";

    /// <summary>The property the Azure SDK reads and writes the parent span from (same format as <c>traceparent</c>).</summary>
    public const string DiagnosticIdProperty = "Diagnostic-Id";

    public static ActivitySource ActivitySource { get; } = new(ActivitySourceName);

    /// <summary>The W3C id of the current span, or <see langword="null"/> when there is no trace.</summary>
    public static (string? TraceParent, string? TraceState) CaptureCurrent() =>
        Activity.Current is { IdFormat: ActivityIdFormat.W3C } current ? (current.Id, current.TraceStateString) : (null, null);

    /// <summary>Reads a parent context stored by <see cref="CaptureCurrent"/>; <see langword="default"/> when there is none or it is broken.</summary>
    public static ActivityContext ParseParent(string? traceParent, string? traceState) =>
        ActivityContext.TryParse(traceParent, traceState, isRemote: true, out var context) ? context : default;

    /// <summary>
    /// Writes the trace context of <paramref name="activity"/> into the properties of an outgoing message:
    /// <c>traceparent</c>, <c>tracestate</c> and <c>Diagnostic-Id</c>, which the Service Bus processor reads to continue the trace.
    /// Properties already set are kept.
    /// </summary>
    public static void Inject(Activity? activity, IDictionary<string, object> properties)
    {
        ArgumentNullException.ThrowIfNull(properties);
        if (activity is not { IdFormat: ActivityIdFormat.W3C, Id: { } id })
        {
            return;
        }

        properties.TryAdd(TraceParentProperty, id);
        properties.TryAdd(DiagnosticIdProperty, id);
        if (!string.IsNullOrEmpty(activity.TraceStateString))
        {
            properties.TryAdd(TraceStateProperty, activity.TraceStateString);
        }
    }

    /// <summary>The trace context a message carries (<c>traceparent</c>, else <c>Diagnostic-Id</c>), or <see langword="default"/>.</summary>
    public static ActivityContext Extract(IReadOnlyDictionary<string, object> properties)
    {
        ArgumentNullException.ThrowIfNull(properties);
        var traceParent = (properties.TryGetValue(TraceParentProperty, out var value) ? value : null) as string
            ?? (properties.TryGetValue(DiagnosticIdProperty, out var diagnosticId) ? diagnosticId : null) as string;
        var traceState = (properties.TryGetValue(TraceStateProperty, out var state) ? state : null) as string;
        return ParseParent(traceParent, traceState);
    }
}

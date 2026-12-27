using System.Reflection;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Shop.Observability;

/// <summary>
/// Distributed tracing, metrics and logs of a service with OpenTelemetry, exported to Azure Application Insights.
/// <list type="bullet">
/// <item>Always on: W3C trace context (<c>traceparent</c>) is read from incoming requests and written to outgoing HTTP calls and
/// Service Bus messages, log records carry TraceId and SpanId, and every response names its trace (<see cref="TraceIdResponseHeader"/>).</item>
/// <item>Application Insights: only when a connection string is configured (<see cref="GetAzureMonitorConnectionString"/>).
/// Without one nothing leaves the process and the service works as before.</item>
/// <item>OTLP (Aspire dashboard, Jaeger, ...): only when <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set, for local debugging.</item>
/// </list>
/// </summary>
public static class ObservabilityExtensions
{
    /// <summary>Response header with the trace id, the <c>operation_Id</c> of the request in Application Insights.</summary>
    public const string TraceIdResponseHeader = "X-Trace-Id";

    /// <summary>W3C Trace Context Level 2 response header: <c>00-{trace id}-{span id}-{flags}</c> of the server span.</summary>
    public const string TraceResponseHeader = "traceresponse";

    /// <summary>Configuration keys of the Application Insights connection string, in the order they are looked up.</summary>
    public static readonly IReadOnlyList<string> ConnectionStringKeys =
    [
        "APPLICATIONINSIGHTS_CONNECTION_STRING",
        "AzureMonitor:ConnectionString",
        "ApplicationInsights:ConnectionString",
    ];

    /// <summary>Endpoint of an OTLP collector; when set, traces, metrics and logs are sent there as well.</summary>
    public const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    /// <summary>Lets the Azure SDK (Service Bus) report its spans through <see cref="System.Diagnostics.ActivitySource"/>.</summary>
    private const string AzureActivitySourceSwitch = "Azure.Experimental.EnableActivitySource";

    /// <summary>
    /// Adds OpenTelemetry to the service. Call it first thing after <c>WebApplication.CreateBuilder</c>.
    /// </summary>
    /// <param name="builder">The application builder.</param>
    /// <param name="serviceName">
    /// <c>service.name</c> of the resource; Application Insights shows it as the cloud role name (Application map, <c>cloud_RoleName</c>).
    /// </param>
    /// <param name="configureTracing">Extra instrumentation of the service, such as SQL Server or MongoDB.</param>
    public static TBuilder AddObservability<TBuilder>(this TBuilder builder, string serviceName, Action<TracerProviderBuilder>? configureTracing = null)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        AppContext.SetSwitch(AzureActivitySourceSwitch, isEnabled: true);

        // TraceId and SpanId in the scope of every log record, so console and container logs can be joined with the traces.
        builder.Logging.Configure(options => options.ActivityTrackingOptions =
            ActivityTrackingOptions.TraceId | ActivityTrackingOptions.SpanId | ActivityTrackingOptions.ParentId);
        builder.Logging.AddSimpleConsole(options => options.IncludeScopes = true);

        var version = Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "unknown";
        var telemetry = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(serviceName, serviceVersion: version, serviceInstanceId: Environment.MachineName)
                .AddAttributes(
                [
                    new("deployment.environment", builder.Environment.EnvironmentName),
                    new("deployment.environment.name", builder.Environment.EnvironmentName),
                ]))
            .WithTracing(tracing =>
            {
                // Azure.*: the Azure SDK clients (Service Bus sender and processor); Shop.*: the spans of this solution (Shop.Messaging).
                tracing
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddSource("Azure.*")
                    .AddSource("Shop.*");
                configureTracing?.Invoke(tracing);
            })
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddMeter("System.Runtime"));

        // Scopes become custom dimensions in Application Insights: MessageId, CorrelationId, ... of a Service Bus message.
        builder.Services.Configure<OpenTelemetryLoggerOptions>(options =>
        {
            options.IncludeScopes = true;
            options.IncludeFormattedMessage = true;
        });

        // Health probes of the containers every few seconds would hide the real requests.
        builder.Services.Configure<AspNetCoreTraceInstrumentationOptions>(options =>
            options.Filter = context => !context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase));

        if (GetAzureMonitorConnectionString(builder.Configuration) is { } connectionString)
        {
            telemetry.UseAzureMonitor(options => options.ConnectionString = connectionString);
        }

        if (!string.IsNullOrWhiteSpace(builder.Configuration[OtlpEndpointKey]))
        {
            // The exporter reads OTEL_EXPORTER_OTLP_ENDPOINT (and _PROTOCOL, _HEADERS) itself.
            telemetry
                .WithTracing(tracing => tracing.AddOtlpExporter())
                .WithMetrics(metrics => metrics.AddOtlpExporter())
                .WithLogging(logging => logging.AddOtlpExporter());
        }

        builder.Services.AddSingleton<IStartupFilter, TraceIdResponseHeaderStartupFilter>();
        return builder;
    }

    /// <summary>The first non-empty value of <see cref="ConnectionStringKeys"/>, or <see langword="null"/> when Application Insights is off.</summary>
    /// <param name="configuration">Application configuration (environment variables, user-secrets, appsettings).</param>
    public static string? GetAzureMonitorConnectionString(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return ConnectionStringKeys.Select(key => configuration[key]).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
    }
}

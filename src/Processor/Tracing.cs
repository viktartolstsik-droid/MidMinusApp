using System.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using RabbitMQ.Client;

namespace Processor;

public static class Tracing
{
    public const string SourceName = "MidMinusApp.Processor";

    public const string EndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    public static readonly ActivitySource Source = new(SourceName);

    // Without an endpoint nothing is recorded, so tests and a local run need no collector.
    public static IServiceCollection AddTracing(this IServiceCollection services, IConfiguration configuration)
    {
        if (string.IsNullOrWhiteSpace(configuration[EndpointKey]))
        {
            return services;
        }

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService("processor"))
            .WithTracing(tracing => tracing
                .AddSource(SourceName)
                // The client reads the trace context from the message headers and continues that trace.
                .AddSource(RabbitMQActivitySource.SubscriberSourceName)
                .AddSource("Npgsql")
                .AddOtlpExporter());
        return services;
    }
}

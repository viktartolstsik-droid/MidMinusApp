using System.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using RabbitMQ.Client;

namespace Ingestor;

public static class Tracing
{
    public const string SourceName = "MidMinusApp.Ingestor";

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
            .ConfigureResource(resource => resource.AddService("ingestor"))
            .WithTracing(tracing => tracing
                .AddSource(SourceName)
                // Built into .NET. It sits below the retry handler, so every attempt is a separate span.
                .AddSource("System.Net.Http")
                // The client also writes the trace context into the message headers.
                .AddSource(RabbitMQActivitySource.PublisherSourceName)
                .AddOtlpExporter());
        return services;
    }
}

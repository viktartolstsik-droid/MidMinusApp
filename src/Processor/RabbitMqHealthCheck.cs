using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Processor;

public sealed class RabbitMqHealthCheck(ReadingConsumer consumer) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(consumer.IsConnected
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("RabbitMQ channel is closed."));
    }
}

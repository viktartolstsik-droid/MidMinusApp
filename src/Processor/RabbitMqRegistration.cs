namespace Processor;

public static class RabbitMqRegistration
{
    public const string ReadyTag = "ready";

    public static IServiceCollection AddRabbitMqConsumer(this IServiceCollection services)
    {
        services.AddSingleton<ReadingConsumer>();
        services.AddHostedService(provider => provider.GetRequiredService<ReadingConsumer>());
        services.AddHealthChecks().AddCheck<RabbitMqHealthCheck>("rabbitmq", tags: [ReadyTag]);
        return services;
    }
}

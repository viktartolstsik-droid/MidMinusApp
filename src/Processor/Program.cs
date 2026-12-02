using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Processor;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<RabbitMqOptions>()
    .Bind(builder.Configuration.GetSection(RabbitMqOptions.SectionName))
    .Validate(o => !string.IsNullOrWhiteSpace(o.Host), "RabbitMQ:Host is required.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.UserName), "RabbitMQ:UserName is required.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.Password), "RabbitMQ:Password is required.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.Queue), "RabbitMQ:Queue is required.")
    .Validate(o => o.ConnectTimeout > TimeSpan.Zero, "RabbitMQ:ConnectTimeout must be positive.")
    .Validate(o => o.RequeueDelay >= TimeSpan.Zero, "RabbitMQ:RequeueDelay must not be negative.")
    .ValidateOnStart();

builder.Services.AddOptions<PostgresOptions>()
    .Bind(builder.Configuration.GetSection(PostgresOptions.SectionName))
    .Validate(o => !string.IsNullOrWhiteSpace(o.Host), "Postgres:Host is required.")
    .Validate(o => o.Port is > 0 and <= 65535, "Postgres:Port must be between 1 and 65535.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.Database), "Postgres:Database is required.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.UserName), "Postgres:UserName is required.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.Password), "Postgres:Password is required.")
    .Validate(o => o.ConnectTimeout > TimeSpan.Zero, "Postgres:ConnectTimeout must be positive.")
    .ValidateOnStart();

builder.Services.AddRabbitMqConsumer();
builder.Services.AddReadingsDatabase();

var app = builder.Build();

// Liveness must not depend on RabbitMQ, otherwise a broker outage restarts a healthy process.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains(RabbitMqRegistration.ReadyTag),
});

app.Run();

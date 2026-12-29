using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Processor;
using Serilog;

var builder = WebApplication.CreateBuilder(args);
// CreateBuilder already adds the console logger. writeToProviders keeps extra providers
// such as the test collector, so the default console must go or every line is written twice.
builder.Logging.ClearProviders();
builder.Services.AddSerilog(
    (services, configuration) => configuration
        .ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .WriteTo.Console(
            outputTemplate: "{Timestamp:yyyy-MM-ddTHH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}"),
    writeToProviders: true);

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

builder.Services.AddOptions<NotificationOptions>()
    .Bind(builder.Configuration.GetSection(NotificationOptions.SectionName))
    .Validate(
        o => o.BaseUrl is { IsAbsoluteUri: true }
            && (o.BaseUrl.Scheme == Uri.UriSchemeHttp || o.BaseUrl.Scheme == Uri.UriSchemeHttps),
        "Notification:BaseUrl must be an absolute http or https URL.")
    .Validate(o => o.MaxAttempts is >= 1 and <= 3, "Notification:MaxAttempts must be from 1 to 3.")
    .Validate(o => o.RetryDelay >= TimeSpan.Zero, "Notification:RetryDelay must not be negative.")
    .Validate(o => o.QueueCapacity is >= 1 and <= 10_000, "Notification:QueueCapacity must be from 1 to 10000.")
    .ValidateOnStart();

builder.Services.AddTracing(builder.Configuration);
builder.Services.AddRabbitMqConsumer();
builder.Services.AddReadingsDatabase();
builder.Services.AddReadingNotifier();

var app = builder.Build();

// Liveness must not depend on RabbitMQ, otherwise a broker outage restarts a healthy process.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains(RabbitMqRegistration.ReadyTag),
});

app.Run();

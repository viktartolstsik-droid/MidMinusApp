using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using Notification;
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

builder.Services.AddOptions<FrontendCorsOptions>()
    .Bind(builder.Configuration.GetSection(FrontendCorsOptions.SectionName))
    .Validate(
        options => options.Origins.Length > 0 && options.Origins.All(IsHttpOrigin),
        "Cors:Origins must list at least one absolute http or https origin.")
    .ValidateOnStart();

builder.Services.AddCors();
builder.Services.AddSignalR();
builder.Services.AddHealthChecks();

var app = builder.Build();

var origins = app.Services.GetRequiredService<IOptions<FrontendCorsOptions>>().Value.Origins;
app.UseCors(policy => policy
    .WithOrigins(origins)
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials());

app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false });
app.MapPost("/internal/readings", NotifyReading);
app.MapHub<ReadingsHub>("/hubs/readings");

app.Run();

static bool IsHttpOrigin(string origin)
{
    return Uri.TryCreate(origin, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && uri.AbsolutePath == "/";
}

static async Task<IResult> NotifyReading(
    HttpRequest request,
    IHubContext<ReadingsHub> hub,
    ILoggerFactory loggerFactory,
    CancellationToken cancellationToken)
{
    var logger = loggerFactory.CreateLogger("Notification.Readings");
    JsonDocument document;
    try
    {
        document = await JsonDocument.ParseAsync(request.Body, cancellationToken: cancellationToken);
    }
    catch (JsonException)
    {
        logger.LogWarning("Rejected unreadable reading notice");
        return Results.BadRequest();
    }

    using (document)
    {
        if (!ReadingPersistedNotification.TryRead(document.RootElement, out var reading) || reading is null)
        {
            logger.LogWarning("Rejected incomplete reading notice");
            return Results.BadRequest();
        }

        using (logger.BeginScope(new Dictionary<string, object> { ["ReadingId"] = reading.ReadingId }))
        {
            await hub.Clients.All.SendAsync("ReadingUpdated", reading, cancellationToken);
            logger.LogInformation(
                "Broadcast readingId {ReadingId} location {Location} type {Type}",
                reading.ReadingId,
                reading.Location,
                reading.Type);
        }

        return Results.NoContent();
    }
}

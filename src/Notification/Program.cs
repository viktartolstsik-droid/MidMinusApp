using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using Notification;

var builder = WebApplication.CreateBuilder(args);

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
    CancellationToken cancellationToken)
{
    JsonDocument document;
    try
    {
        document = await JsonDocument.ParseAsync(request.Body, cancellationToken: cancellationToken);
    }
    catch (JsonException)
    {
        return Results.BadRequest();
    }

    using (document)
    {
        if (!ReadingPersistedNotification.TryRead(document.RootElement, out var reading))
        {
            return Results.BadRequest();
        }

        await hub.Clients.All.SendAsync("ReadingUpdated", reading, cancellationToken);
        return Results.NoContent();
    }
}

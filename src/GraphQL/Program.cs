using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using GraphQL;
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

builder.Services.AddOptions<PostgresOptions>()
    .Bind(builder.Configuration.GetSection(PostgresOptions.SectionName))
    .Validate(o => !string.IsNullOrWhiteSpace(o.Host), "Postgres:Host is required.")
    .Validate(o => o.Port is > 0 and <= 65535, "Postgres:Port must be between 1 and 65535.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.Database), "Postgres:Database is required.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.UserName), "Postgres:UserName is required.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.Password), "Postgres:Password is required.")
    .Validate(o => o.ConnectTimeout > TimeSpan.Zero, "Postgres:ConnectTimeout must be positive.")
    .ValidateOnStart();

builder.Services.AddOptions<SeedOptions>()
    .Bind(builder.Configuration.GetSection(SeedOptions.SectionName));

builder.Services.AddOptions<FrontendCorsOptions>()
    .Bind(builder.Configuration.GetSection(FrontendCorsOptions.SectionName))
    .Validate(
        options => options.Origins.Length > 0 && options.Origins.All(FrontendCorsOptions.IsExactHttpOrigin),
        "Cors:Origins must list at least one origin written as scheme://host[:port], with no path or query.")
    .ValidateOnStart();

builder.Services.AddCors();
builder.Services.AddReadingsDatabase();
builder.Services.AddHostedService<ReadingsSeeder>();
builder.Services.AddReadingsSchema();
builder.Services.AddRequestTimeouts();

var app = builder.Build();

var origins = app.Services.GetRequiredService<IOptions<FrontendCorsOptions>>().Value.Origins;
app.UseCors(policy => policy
    .WithOrigins(origins)
    .WithMethods(HttpMethods.Get, HttpMethods.Post)
    .WithHeaders("Content-Type"));

app.UseRequestTimeouts();
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains(ReadingsRegistration.ReadyTag),
});
app.MapReadingsApi();
app.MapGraphQL();

app.Run();

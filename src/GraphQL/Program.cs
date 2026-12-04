using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using GraphQL;

var builder = WebApplication.CreateBuilder(args);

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

builder.Services.AddReadingsDatabase();
builder.Services.AddHostedService<ReadingsSeeder>();
builder.Services.AddReadingsSchema();
builder.Services.AddRequestTimeouts();

var app = builder.Build();

app.UseRequestTimeouts();
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains(ReadingsRegistration.ReadyTag),
});
app.MapReadingsApi();
app.MapGraphQL();

app.Run();

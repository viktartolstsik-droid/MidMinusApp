using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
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

builder.Services.AddOptions<FrontendCorsOptions>()
    .Bind(builder.Configuration.GetSection(FrontendCorsOptions.SectionName))
    .Validate(
        options => options.Origins.Length > 0 && options.Origins.All(IsHttpOrigin),
        "Cors:Origins must list at least one absolute http or https origin.")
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
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials());

app.UseRequestTimeouts();
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains(ReadingsRegistration.ReadyTag),
});
app.MapReadingsApi();
app.MapGraphQL();

app.Run();

static bool IsHttpOrigin(string origin)
{
    return Uri.TryCreate(origin, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && uri.AbsolutePath == "/";
}

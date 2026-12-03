extern alias GraphQLApp;

using System.Text.Json;
using HotChocolate;
using Microsoft.AspNetCore.Mvc.Testing;
using HotChocolate.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using ProcessorReading = Processor.Reading;

namespace GraphQL.Tests;

public sealed class PostgresFixture : IAsyncLifetime
{
    public static readonly DateTimeOffset OlderAt = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

    public static readonly DateTimeOffset NewerAt = new(2026, 6, 1, 10, 1, 0, TimeSpan.Zero);

    public PostgreSqlContainer Container { get; } = new PostgreSqlBuilder("postgres:16-alpine")
        .WithDatabase("midminus")
        .WithUsername("midminus")
        .WithPassword("change-me")
        .Build();

    public ServiceProvider? Provider { get; private set; }

    private WebApplicationFactory<GraphQLApp::Program>? gateway;

    public HttpClient RestClient =>
        (gateway ??= GatewayClient.Create(Container.GetConnectionString())).CreateClient();

    public async Task InitializeAsync()
    {
        await Container.StartAsync();

        var processorOptions = new DbContextOptionsBuilder<Processor.ReadingsDbContext>()
            .UseNpgsql(Container.GetConnectionString())
            .Options;
        await using (var db = new Processor.ReadingsDbContext(processorOptions))
        {
            await db.Database.MigrateAsync();
            db.Readings.AddRange(
                Row("kitchen", "air_quality.pm25", 11.5m, OlderAt),
                Row("kitchen", "air_quality.pm25", 12.25m, NewerAt),
                Row("kitchen", "air_quality.co2", 800m, NewerAt),
                Row("hall", "air_quality.pm25", 3m, NewerAt));
            await db.SaveChangesAsync();
        }

        var connection = new NpgsqlConnectionStringBuilder(Container.GetConnectionString());
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptions<PostgresOptions>().Configure(options =>
        {
            options.Host = connection.Host!;
            options.Port = connection.Port;
            options.Database = connection.Database!;
            options.UserName = connection.Username!;
            options.Password = connection.Password!;
        });
        services.AddReadingsDatabase();
        services.AddReadingsSchema();
        Provider = services.BuildServiceProvider();
    }

    public async Task DisposeAsync()
    {
        if (gateway is not null)
        {
            await gateway.DisposeAsync();
        }

        if (Provider is not null)
        {
            await Provider.DisposeAsync();
        }

        await Container.DisposeAsync();
    }

    private static ProcessorReading Row(string location, string type, decimal value, DateTimeOffset ingestedAt) => new()
    {
        Id = Guid.NewGuid(),
        SourceId = $"{location}:{type}",
        Location = location,
        Type = type,
        Value = value,
        Unit = string.Empty,
        IngestedAt = ingestedAt,
        CreatedAt = ingestedAt,
    };
}

public sealed class ReadingsQueryTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task LocationAndPm25_ReturnsExpectedPage()
    {
        var executor = await postgres.Provider!.GetRequestExecutorAsync();

        var first = await ExecuteAsync(executor, after: null);
        var firstPage = Page(first);
        Assert.Equal(2, firstPage.TotalCount);
        Assert.True(firstPage.HasNextPage);
        Assert.Equal(["kitchen", "air_quality.pm25", "kitchen:air_quality.pm25"], [firstPage.Location, firstPage.Type, firstPage.SourceId]);
        Assert.Equal(12.25m, firstPage.Value);
        Assert.Equal(PostgresFixture.NewerAt, firstPage.IngestedAt);

        var second = await ExecuteAsync(executor, firstPage.EndCursor);
        var secondPage = Page(second);
        Assert.Equal(2, secondPage.TotalCount);
        Assert.False(secondPage.HasNextPage);
        Assert.Equal(11.5m, secondPage.Value);
        Assert.Equal(PostgresFixture.OlderAt, secondPage.IngestedAt);
        Assert.Equal("air_quality.pm25", secondPage.Type);
    }

    [Fact]
    public async Task LatestReading_ReturnsNewestPm25ForLocation()
    {
        var executor = await postgres.Provider!.GetRequestExecutorAsync();
        var result = await executor.ExecuteAsync("""
            query {
              latestReading(location: "kitchen", type: "air_quality.pm25") {
                location
                type
                value
                ingestedAt
              }
            }
            """);

        using var document = Json(result);
        var reading = document.RootElement.GetProperty("data").GetProperty("latestReading");
        Assert.Equal("kitchen", reading.GetProperty("location").GetString());
        Assert.Equal("air_quality.pm25", reading.GetProperty("type").GetString());
        Assert.Equal(12.25m, reading.GetProperty("value").GetDecimal());
        Assert.Equal(PostgresFixture.NewerAt, reading.GetProperty("ingestedAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task FirstAboveLimit_IsRejected()
    {
        var executor = await postgres.Provider!.GetRequestExecutorAsync();
        var result = await executor.ExecuteAsync("""
            query {
              readings(first: 101) {
                nodes { sourceId }
              }
            }
            """);

        var operation = result.ExpectOperationResult();
        Assert.NotNull(operation.Errors);
        Assert.Contains(
            operation.Errors,
            error => error.Message.Contains("maximum allowed items per page", StringComparison.Ordinal));
    }

    private static async Task<OperationResult> ExecuteAsync(IRequestExecutor executor, string? after)
    {
        var request = OperationRequestBuilder.New()
            .SetDocument("""
                query($after: String) {
                  readings(
                    where: { location: { eq: "kitchen" }, type: { eq: "air_quality.pm25" } }
                    order: [{ ingestedAt: DESC }]
                    first: 1
                    after: $after
                  ) {
                    nodes { location type value sourceId ingestedAt }
                    pageInfo { hasNextPage endCursor }
                    totalCount
                  }
                }
                """)
            .SetVariableValues(new Dictionary<string, object?> { ["after"] = after })
            .Build();
        var result = await executor.ExecuteAsync(request);
        return result.ExpectOperationResult();
    }

    private static PageResult Page(OperationResult result)
    {
        using var document = Json(result);
        var readings = document.RootElement.GetProperty("data").GetProperty("readings");
        var node = readings.GetProperty("nodes").EnumerateArray().Single();
        var pageInfo = readings.GetProperty("pageInfo");
        return new PageResult(
            node.GetProperty("location").GetString()!,
            node.GetProperty("type").GetString()!,
            node.GetProperty("sourceId").GetString()!,
            node.GetProperty("value").GetDecimal(),
            node.GetProperty("ingestedAt").GetDateTimeOffset(),
            readings.GetProperty("totalCount").GetInt32(),
            pageInfo.GetProperty("hasNextPage").GetBoolean(),
            pageInfo.GetProperty("endCursor").GetString()!);
    }

    private static JsonDocument Json(IExecutionResult result)
    {
        var operation = result.ExpectOperationResult();
        var json = operation.ToJson();
        Assert.True(operation.Errors is null || operation.Errors.Count == 0, json);
        return JsonDocument.Parse(json);
    }

    private sealed record PageResult(
        string Location,
        string Type,
        string SourceId,
        decimal Value,
        DateTimeOffset IngestedAt,
        int TotalCount,
        bool HasNextPage,
        string EndCursor);
}

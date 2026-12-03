extern alias GraphQLApp;

using System.Text.Json;
using HotChocolate;
using Microsoft.AspNetCore.Mvc.Testing;
using HotChocolate.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;
using Testcontainers.PostgreSql;
using ProcessorReading = Processor.Reading;

namespace GraphQL.Tests;

public sealed class AggregationFixture : IAsyncLifetime
{
    public static readonly DateTimeOffset From = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

    public static readonly DateTimeOffset To = new(2026, 6, 1, 11, 30, 0, TimeSpan.Zero);

    public static readonly DateTimeOffset TieAt = new(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);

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
                Row("kitchen", "air_quality.pm25", 999m, From.AddSeconds(-1)),
                Row("kitchen", "air_quality.pm25", 2m, From),
                Row("kitchen", "air_quality.pm25", 10m, new DateTimeOffset(2026, 6, 1, 10, 15, 0, TimeSpan.Zero)),
                Row("kitchen", "air_quality.pm25", 30m, new DateTimeOffset(2026, 6, 1, 10, 45, 0, TimeSpan.Zero)),
                Row("kitchen", "air_quality.pm25", 20m, new DateTimeOffset(2026, 6, 1, 11, 15, 0, TimeSpan.Zero)),
                Row("kitchen", "air_quality.co2", 400m, new DateTimeOffset(2026, 6, 1, 10, 20, 0, TimeSpan.Zero)),
                Row("kitchen", "air_quality.co2", 600m, new DateTimeOffset(2026, 6, 1, 11, 20, 0, TimeSpan.Zero)),
                Row("kitchen", "air_quality.co2", 1m, To.AddSeconds(1)),
                Row("hall", "air_quality.pm25", 4m, new DateTimeOffset(2026, 6, 1, 10, 30, 0, TimeSpan.Zero)),
                Row("hall", "air_quality.pm25", 6m, To),
                Row("kitchen", "air_quality.co2", 10m, TieAt, Guid.Parse("00000000-0000-0000-0000-000000000001")),
                Row("kitchen", "air_quality.pm25", 20m, TieAt, Guid.Parse("00000000-0000-0000-0000-000000000002")),
                Row("hall", "air_quality.co2", 30m, TieAt, Guid.Parse("00000000-0000-0000-0000-000000000003")));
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

    private static ProcessorReading Row(string location, string type, decimal value, DateTimeOffset ingestedAt, Guid? id = null) => new()
    {
        Id = id ?? Guid.NewGuid(),
        SourceId = $"{location}:{type}",
        Location = location,
        Type = type,
        Value = value,
        Unit = string.Empty,
        IngestedAt = ingestedAt,
        CreatedAt = ingestedAt,
    };
}

public sealed class AggregationQueryTests(AggregationFixture postgres) : IClassFixture<AggregationFixture>
{
    [Fact]
    public async Task Aggregations_MatchReferenceSql_AndKeepCo2ApartFromPm25()
    {
        var executor = await postgres.Provider!.GetRequestExecutorAsync();
        var result = await executor.ExecuteAsync(OperationRequestBuilder.New()
            .SetDocument("""
                query($from: DateTime!, $to: DateTime!) {
                  byHour: aggregationsByTime(from: $from, to: $to, bucket: HOUR) {
                    bucketStart
                    location
                    type
                    avg
                    min
                    max
                    count
                  }
                  byHourDefault: aggregationsByTime(from: $from, to: $to) {
                    bucketStart
                    location
                    type
                    avg
                    min
                    max
                    count
                  }
                  byDay: aggregationsByTime(from: $from, to: $to, bucket: DAY, location: "kitchen") {
                    bucketStart
                    location
                    type
                    avg
                    min
                    max
                    count
                  }
                  byLocation: aggregationsByLocation(from: $from, to: $to, type: "air_quality.pm25") {
                    location
                    avg
                    min
                    max
                    count
                    latestValue
                    latestAt
                  }
                  byType: aggregationsByType(from: $from, to: $to) {
                    type
                    avg
                    min
                    max
                    count
                    latestValue
                    latestAt
                  }
                }
                """)
            .SetVariableValues(new Dictionary<string, object?>
            {
                ["from"] = AggregationFixture.From,
                ["to"] = AggregationFixture.To,
            })
            .Build());

        using var document = Json(result);
        var data = document.RootElement.GetProperty("data");
        var byHour = TimeRows(data.GetProperty("byHour"));
        Assert.Equal(byHour, TimeRows(data.GetProperty("byHourDefault")));
        var byDay = TimeRows(data.GetProperty("byDay"));
        var byLocation = LocationRows(data.GetProperty("byLocation"));
        var byType = TypeRows(data.GetProperty("byType"));

        var connectionString = new NpgsqlConnectionStringBuilder(postgres.Container.GetConnectionString())
        {
            Timezone = "UTC",
        }.ConnectionString;
        Assert.Equal(await TimeSql(connectionString, "hour", location: null, type: null), byHour);
        Assert.Equal(await TimeSql(connectionString, "day", location: "kitchen", type: null), byDay);
        Assert.Equal(await LocationSql(connectionString, "air_quality.pm25"), byLocation);
        Assert.Equal(await TypeSql(connectionString, location: null), byType);

        var co2 = byType.Single(row => row.Type == "air_quality.co2");
        var pm25 = byType.Single(row => row.Type == "air_quality.pm25");
        Assert.Equal(2, co2.Count);
        Assert.Equal(500m, co2.Avg);
        Assert.Equal(600m, co2.LatestValue);
        Assert.Equal(new DateTimeOffset(2026, 6, 1, 11, 20, 0, TimeSpan.Zero), co2.LatestAt);
        Assert.Equal(6, pm25.Count);
        Assert.Equal(12m, pm25.Avg);

        var kitchenHour = byHour.Single(row =>
            row.BucketStart == AggregationFixture.From
            && row.Location == "kitchen"
            && row.Type == "air_quality.pm25");
        Assert.Equal(3, kitchenHour.Count);
        Assert.Equal(14m, kitchenHour.Avg);
        Assert.Equal(2m, kitchenHour.Min);
        Assert.Equal(30m, kitchenHour.Max);

        var kitchen = byLocation.Single(row => row.Location == "kitchen");
        Assert.Equal(15.5m, kitchen.Avg);
        Assert.Equal(20m, kitchen.LatestValue);
        Assert.Equal(new DateTimeOffset(2026, 6, 1, 11, 15, 0, TimeSpan.Zero), kitchen.LatestAt);
    }

    [Fact]
    public async Task SameInstantWindow_WithDifferentOffsets_ReturnsTheSameRows()
    {
        var executor = await postgres.Provider!.GetRequestExecutorAsync();
        var utc = await ByType(executor, "2026-06-01T10:00:00Z", "2026-06-01T11:30:00Z");
        var plus = await ByType(executor, "2026-06-01T13:00:00+03:00", "2026-06-01T14:30:00+03:00");
        var minus = await ByType(executor, "2026-06-01T05:00:00-05:00", "2026-06-01T06:30:00-05:00");

        Assert.Equal(utc, plus);
        Assert.Equal(utc, minus);
        Assert.Equal(500m, utc.Single(row => row.Type == "air_quality.co2").Avg);
    }

    [Fact]
    public async Task EmptyWindow_ReturnsNoRows()
    {
        var executor = await postgres.Provider!.GetRequestExecutorAsync();
        var rows = await ByType(executor, "2020-01-01T00:00:00Z", "2020-01-02T00:00:00Z");
        Assert.Empty(rows);
    }

    [Fact]
    public async Task LocationAndTypeTogether_KeepOnlyThatSeries()
    {
        var executor = await postgres.Provider!.GetRequestExecutorAsync();
        var result = await executor.ExecuteAsync("""
            query {
              aggregationsByTime(
                from: "2026-06-01T10:00:00Z"
                to: "2026-06-01T11:30:00Z"
                location: "kitchen"
                type: "air_quality.pm25"
              ) {
                bucketStart
                location
                type
                avg
                min
                max
                count
              }
            }
            """);

        using var document = Json(result);
        var rows = TimeRows(document.RootElement.GetProperty("data").GetProperty("aggregationsByTime"));
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Equal(("kitchen", "air_quality.pm25"), (row.Location, row.Type)));
        Assert.Equal(3, rows.Single(row => row.BucketStart == AggregationFixture.From).Count);
        Assert.Equal(1, rows.Single(row => row.BucketStart == AggregationFixture.From.AddHours(1)).Count);
    }

    [Fact]
    public async Task SameTimestamp_UsesHigherIdAsLatest()
    {
        var executor = await postgres.Provider!.GetRequestExecutorAsync();
        var at = "2026-07-01T12:00:00Z";
        var byLocation = await executor.ExecuteAsync($$"""
            query {
              aggregationsByLocation(from: "{{at}}", to: "{{at}}") {
                location
                count
                latestValue
                latestAt
                avg
                min
                max
              }
            }
            """);
        var byType = await executor.ExecuteAsync($$"""
            query {
              aggregationsByType(from: "{{at}}", to: "{{at}}") {
                type
                count
                latestValue
                latestAt
                avg
                min
                max
              }
            }
            """);

        using var locationDocument = Json(byLocation);
        using var typeDocument = Json(byType);
        var locations = LocationRows(locationDocument.RootElement.GetProperty("data").GetProperty("aggregationsByLocation"));
        var types = TypeRows(typeDocument.RootElement.GetProperty("data").GetProperty("aggregationsByType"));

        Assert.Equal(20m, locations.Single(row => row.Location == "kitchen").LatestValue);
        Assert.Equal(2, locations.Single(row => row.Location == "kitchen").Count);
        Assert.Equal(30m, types.Single(row => row.Type == "air_quality.co2").LatestValue);
        Assert.Equal(2, types.Single(row => row.Type == "air_quality.co2").Count);
    }

    [Fact]
    public async Task ReversedWindow_IsRejectedOnEveryAggregation()
    {
        var executor = await postgres.Provider!.GetRequestExecutorAsync();
        foreach (var field in new[] { "aggregationsByTime", "aggregationsByLocation", "aggregationsByType" })
        {
            var result = await executor.ExecuteAsync($$"""
                query {
                  {{field}}(from: "2026-06-02T00:00:00Z", to: "2026-06-01T00:00:00Z") {
                    __typename
                  }
                }
                """);
            var operation = result.ExpectOperationResult();
            Assert.Contains(operation.Errors!, error => error.Message.Contains("from must not be after to"));
        }
    }

    [Fact]
    public async Task HourWindow_IsCappedAt31Days_AndDayWindow_At366()
    {
        var executor = await postgres.Provider!.GetRequestExecutorAsync();

        var tooManyHours = await executor.ExecuteAsync("""
            query {
              aggregationsByTime(
                from: "2026-08-01T00:00:00Z"
                to: "2026-09-02T00:00:00Z"
                bucket: HOUR
              ) { count }
            }
            """);
        Assert.Contains(
            tooManyHours.ExpectOperationResult().Errors!,
            error => error.Message.Contains("31"));

        var oneMonthOfHours = await executor.ExecuteAsync("""
            query {
              aggregationsByTime(
                from: "2026-08-01T00:00:00Z"
                to: "2026-09-01T00:00:00Z"
                bucket: HOUR
              ) { count }
            }
            """);
        using (var allowed = Json(oneMonthOfHours))
        {
            Assert.Equal(0, allowed.RootElement.GetProperty("data").GetProperty("aggregationsByTime").GetArrayLength());
        }

        var oneMonthOfDays = await executor.ExecuteAsync("""
            query {
              aggregationsByTime(
                from: "2026-08-01T00:00:00Z"
                to: "2026-09-02T00:00:00Z"
                bucket: DAY
              ) { count }
            }
            """);
        using (var allowedDays = Json(oneMonthOfDays))
        {
            Assert.Equal(0, allowedDays.RootElement.GetProperty("data").GetProperty("aggregationsByTime").GetArrayLength());
        }

        var tooManyDays = await executor.ExecuteAsync("""
            query {
              aggregationsByTime(
                from: "2026-08-01T00:00:00Z"
                to: "2027-08-02T00:00:01Z"
                bucket: DAY
              ) { count }
            }
            """);
        Assert.Contains(
            tooManyDays.ExpectOperationResult().Errors!,
            error => error.Message.Contains("366"));
    }

    private static async Task<List<TypeRow>> ByType(IRequestExecutor executor, string from, string to)
    {
        var result = await executor.ExecuteAsync($$"""
            query {
              aggregationsByType(from: "{{from}}", to: "{{to}}") {
                type
                avg
                min
                max
                count
                latestValue
                latestAt
              }
            }
            """);
        using var document = Json(result);
        return TypeRows(document.RootElement.GetProperty("data").GetProperty("aggregationsByType"));
    }

    private static async Task<List<TimeRow>> TimeSql(
        string connectionString,
        string bucket,
        string? location,
        string? type)
    {
        var rows = new List<TimeRow>();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT date_trunc(@bucket, "IngestedAt", 'UTC') AS bucket_start,
                   "Location",
                   "Type",
                   AVG("Value"),
                   MIN("Value"),
                   MAX("Value"),
                   COUNT(*)::int
            FROM "Readings"
            WHERE "IngestedAt" >= @from
              AND "IngestedAt" <= @to
              AND (@location IS NULL OR "Location" = @location)
              AND (@type IS NULL OR "Type" = @type)
            GROUP BY 1, 2, 3
            ORDER BY 1, 2, 3
            """, connection);
        command.Parameters.AddWithValue("bucket", bucket);
        command.Parameters.AddWithValue("from", AggregationFixture.From);
        command.Parameters.AddWithValue("to", AggregationFixture.To);
        command.Parameters.Add(new NpgsqlParameter("location", NpgsqlDbType.Text) { Value = (object?)location ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("type", NpgsqlDbType.Text) { Value = (object?)type ?? DBNull.Value });
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(new TimeRow(
                reader.GetFieldValue<DateTimeOffset>(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetDecimal(3),
                reader.GetDecimal(4),
                reader.GetDecimal(5),
                reader.GetInt32(6)));
        }

        return rows;
    }

    private static async Task<List<LocationRow>> LocationSql(string connectionString, string type)
    {
        var rows = new List<LocationRow>();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT "Location",
                   AVG("Value"),
                   MIN("Value"),
                   MAX("Value"),
                   COUNT(*)::int,
                   (ARRAY_AGG("Value" ORDER BY "IngestedAt" DESC, "Id" DESC))[1],
                   (ARRAY_AGG("IngestedAt" ORDER BY "IngestedAt" DESC, "Id" DESC))[1]
            FROM "Readings"
            WHERE "IngestedAt" >= @from
              AND "IngestedAt" <= @to
              AND "Type" = @type
            GROUP BY "Location"
            ORDER BY "Location"
            """, connection);
        command.Parameters.AddWithValue("from", AggregationFixture.From);
        command.Parameters.AddWithValue("to", AggregationFixture.To);
        command.Parameters.AddWithValue("type", type);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(new LocationRow(
                reader.GetString(0),
                reader.GetDecimal(1),
                reader.GetDecimal(2),
                reader.GetDecimal(3),
                reader.GetInt32(4),
                reader.GetDecimal(5),
                reader.GetFieldValue<DateTimeOffset>(6)));
        }

        return rows;
    }

    private static async Task<List<TypeRow>> TypeSql(string connectionString, string? location)
    {
        var rows = new List<TypeRow>();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT "Type",
                   AVG("Value"),
                   MIN("Value"),
                   MAX("Value"),
                   COUNT(*)::int,
                   (ARRAY_AGG("Value" ORDER BY "IngestedAt" DESC, "Id" DESC))[1],
                   (ARRAY_AGG("IngestedAt" ORDER BY "IngestedAt" DESC, "Id" DESC))[1]
            FROM "Readings"
            WHERE "IngestedAt" >= @from
              AND "IngestedAt" <= @to
              AND (@location IS NULL OR "Location" = @location)
            GROUP BY "Type"
            ORDER BY "Type"
            """, connection);
        command.Parameters.AddWithValue("from", AggregationFixture.From);
        command.Parameters.AddWithValue("to", AggregationFixture.To);
        command.Parameters.Add(new NpgsqlParameter("location", NpgsqlDbType.Text) { Value = (object?)location ?? DBNull.Value });
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(new TypeRow(
                reader.GetString(0),
                reader.GetDecimal(1),
                reader.GetDecimal(2),
                reader.GetDecimal(3),
                reader.GetInt32(4),
                reader.GetDecimal(5),
                reader.GetFieldValue<DateTimeOffset>(6)));
        }

        return rows;
    }

    private static List<TimeRow> TimeRows(JsonElement array) =>
        array.EnumerateArray().Select(row => new TimeRow(
            row.GetProperty("bucketStart").GetDateTimeOffset(),
            row.GetProperty("location").GetString()!,
            row.GetProperty("type").GetString()!,
            row.GetProperty("avg").GetDecimal(),
            row.GetProperty("min").GetDecimal(),
            row.GetProperty("max").GetDecimal(),
            row.GetProperty("count").GetInt32())).ToList();

    private static List<LocationRow> LocationRows(JsonElement array) =>
        array.EnumerateArray().Select(row => new LocationRow(
            row.GetProperty("location").GetString()!,
            row.GetProperty("avg").GetDecimal(),
            row.GetProperty("min").GetDecimal(),
            row.GetProperty("max").GetDecimal(),
            row.GetProperty("count").GetInt32(),
            row.GetProperty("latestValue").GetDecimal(),
            row.GetProperty("latestAt").GetDateTimeOffset())).ToList();

    private static List<TypeRow> TypeRows(JsonElement array) =>
        array.EnumerateArray().Select(row => new TypeRow(
            row.GetProperty("type").GetString()!,
            row.GetProperty("avg").GetDecimal(),
            row.GetProperty("min").GetDecimal(),
            row.GetProperty("max").GetDecimal(),
            row.GetProperty("count").GetInt32(),
            row.GetProperty("latestValue").GetDecimal(),
            row.GetProperty("latestAt").GetDateTimeOffset())).ToList();

    private static JsonDocument Json(IExecutionResult result)
    {
        var operation = result.ExpectOperationResult();
        var json = operation.ToJson();
        Assert.True(operation.Errors is null || operation.Errors.Count == 0, json);
        return JsonDocument.Parse(json);
    }

    private sealed record TimeRow(
        DateTimeOffset BucketStart,
        string Location,
        string Type,
        decimal Avg,
        decimal Min,
        decimal Max,
        int Count);

    private sealed record LocationRow(
        string Location,
        decimal Avg,
        decimal Min,
        decimal Max,
        int Count,
        decimal LatestValue,
        DateTimeOffset LatestAt);

    private sealed record TypeRow(
        string Type,
        decimal Avg,
        decimal Min,
        decimal Max,
        int Count,
        decimal LatestValue,
        DateTimeOffset LatestAt);
}

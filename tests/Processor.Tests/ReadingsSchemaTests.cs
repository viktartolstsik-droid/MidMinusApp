using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Testcontainers.PostgreSql;

namespace Processor.Tests;

public sealed class PostgresFixture : IAsyncLifetime
{
    public PostgreSqlContainer Container { get; } = new PostgreSqlBuilder("postgres:16-alpine")
        .WithDatabase("midminus")
        .WithUsername("midminus")
        .WithPassword("change-me")
        .Build();

    public Task InitializeAsync() => Container.StartAsync();

    public Task DisposeAsync() => Container.DisposeAsync().AsTask();
}

public sealed class ReadingsSchemaTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task CleanDatabase_MatchesReadingsTable()
    {
        await using var db = CreateContext();
        await using var provider = CreateProvider();
        var contexts = provider.GetRequiredService<IDbContextFactory<ReadingsDbContext>>();
        var before = await new PostgresHealthCheck(contexts).CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Unhealthy, before.Status);

        await db.Database.MigrateAsync();

        var after = await new PostgresHealthCheck(contexts).CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Healthy, after.Status);

        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync();
        }

        Assert.Equal(
            [
                "Id|uuid||||NO|gen_random_uuid()",
                "SourceId|character varying|255|||NO|",
                "Location|character varying|100|||NO|",
                "Type|character varying|50|||NO|",
                "Value|numeric||18|4|NO|",
                "Unit|character varying|20|||YES|",
                "IngestedAt|timestamp with time zone||||NO|",
                "CreatedAt|timestamp with time zone||||NO|now()",
            ],
            await ReadLinesAsync(connection, """
                SELECT column_name || '|' || data_type || '|' || COALESCE(character_maximum_length::text, '') || '|'
                    || COALESCE(numeric_precision::text, '') || '|' || COALESCE(numeric_scale::text, '') || '|'
                    || is_nullable || '|' || COALESCE(column_default, '')
                FROM information_schema.columns
                WHERE table_schema = 'public' AND table_name = 'Readings'
                ORDER BY ordinal_position
                """));
        Assert.Equal(
            ["UNIQUE (\"SourceId\", \"IngestedAt\")"],
            await ReadLinesAsync(connection, """
                SELECT pg_get_constraintdef(oid)
                FROM pg_constraint
                WHERE conname = 'uq_readings_source_ingested'
                """));
        Assert.Equal(
            [
                "CREATE INDEX idx_readings_ingested_at ON public.\"Readings\" USING btree (\"IngestedAt\" DESC)",
                "CREATE INDEX idx_readings_location_type_time ON public.\"Readings\" USING btree (\"Location\", \"Type\", \"IngestedAt\" DESC)",
            ],
            await ReadLinesAsync(connection, """
                SELECT indexdef
                FROM pg_indexes
                WHERE schemaname = 'public'
                  AND tablename = 'Readings'
                  AND indexname IN ('idx_readings_ingested_at', 'idx_readings_location_type_time')
                ORDER BY indexname
                """));
    }

    [Fact]
    public async Task UnreachablePostgres_ReadyIsUnhealthy()
    {
        var services = new ServiceCollection();
        services.AddDbContextFactory<ReadingsDbContext>(options => options.UseNpgsql(
            "Host=127.0.0.1;Port=1;Database=midminus;Username=midminus;Password=change-me;Timeout=1"));
        await using var provider = services.BuildServiceProvider();
        var health = await new PostgresHealthCheck(provider.GetRequiredService<IDbContextFactory<ReadingsDbContext>>())
            .CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Unhealthy, health.Status);
    }

    private ReadingsDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<ReadingsDbContext>()
            .UseNpgsql(postgres.Container.GetConnectionString())
            .Options;
        return new ReadingsDbContext(options);
    }

    private ServiceProvider CreateProvider()
    {
        var services = new ServiceCollection();
        services.AddDbContextFactory<ReadingsDbContext>(options => options.UseNpgsql(postgres.Container.GetConnectionString()));
        return services.BuildServiceProvider();
    }

    private static async Task<string[]> ReadLinesAsync(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        var lines = new List<string>();
        while (await reader.ReadAsync())
        {
            lines.Add(reader.GetString(0));
        }

        return [.. lines];
    }
}

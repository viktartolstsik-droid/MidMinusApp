using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using ProcessorReading = Processor.Reading;

namespace GraphQL.Tests;

public sealed class ReadingsSeedTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer container = new PostgreSqlBuilder("postgres:16-alpine")
        .WithDatabase("midminus")
        .WithUsername("midminus")
        .WithPassword("change-me")
        .Build();

    public async Task InitializeAsync()
    {
        await container.StartAsync();
        await using var db = ProcessorDb();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => container.DisposeAsync().AsTask();

    [Fact]
    public async Task Flag_FillsEmptyReadingsAndLeavesProcessorRows()
    {
        await using (var off = GatewayClient.Create(container.GetConnectionString()))
        {
            using var client = off.CreateClient();
            using var health = await client.GetAsync("/health");
            health.EnsureSuccessStatusCode();
            await Task.Delay(TimeSpan.FromMilliseconds(400));
            using var empty = JsonDocument.Parse(await client.GetStringAsync("/api/readings?limit=100"));
            Assert.Equal(0, empty.RootElement.GetProperty("totalCount").GetInt32());
        }

        var kept = new ProcessorReading
        {
            Id = Guid.NewGuid(),
            SourceId = "kitchen:energy",
            Location = "kitchen",
            Type = "energy",
            Value = 999m,
            Unit = "kWh",
            IngestedAt = ReadingsSeed.EarlierAt,
            CreatedAt = ReadingsSeed.EarlierAt,
        };
        var extra = new ProcessorReading
        {
            Id = Guid.NewGuid(),
            SourceId = "cellar:energy",
            Location = "cellar",
            Type = "energy",
            Value = 4m,
            Unit = "kWh",
            IngestedAt = ReadingsSeed.LaterAt,
            CreatedAt = ReadingsSeed.LaterAt,
        };
        await using (var db = ProcessorDb())
        {
            db.Readings.AddRange(kept, extra);
            await db.SaveChangesAsync();
        }

        await using var gateway = GatewayClient.Create(container.GetConnectionString(), seed: true);
        using var seeded = gateway.CreateClient();
        using var document = await WaitForCountAsync(seeded, ReadingsSeed.Count + 1);
        var nodes = document.RootElement.GetProperty("nodes").EnumerateArray().ToList();
        var locations = nodes.Select(node => node.GetProperty("location").GetString()).ToHashSet();
        var types = nodes.Select(node => node.GetProperty("type").GetString()).ToHashSet();
        foreach (var location in ReadingsSeed.Locations)
        {
            Assert.Contains(location, locations);
        }

        foreach (var type in ReadingsSeed.Types)
        {
            Assert.Contains(type, types);
        }

        await using var check = ProcessorDb();
        var stored = await check.Readings.SingleAsync(row => row.Id == kept.Id);
        Assert.Equal(999m, stored.Value);
        Assert.Equal("kWh", stored.Unit);
        var cellar = await check.Readings.SingleAsync(row => row.Id == extra.Id);
        Assert.Equal(4m, cellar.Value);

        await using var contexts = await gateway.Services
            .GetRequiredService<IDbContextFactory<ReadingsDbContext>>()
            .CreateDbContextAsync();
        Assert.Equal(0, await ReadingsSeed.InsertMissingAsync(contexts, CancellationToken.None));
        Assert.Equal(ReadingsSeed.Count + 1, await check.Readings.CountAsync());
    }

    private Processor.ReadingsDbContext ProcessorDb() =>
        new(new DbContextOptionsBuilder<Processor.ReadingsDbContext>()
            .UseNpgsql(container.GetConnectionString())
            .Options);

    private static async Task<JsonDocument> WaitForCountAsync(HttpClient client, int count)
    {
        string body = "";
        for (var attempt = 0; attempt < 50; attempt++)
        {
            body = await client.GetStringAsync("/api/readings?limit=100");
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.GetProperty("totalCount").GetInt32() == count)
            {
                return JsonDocument.Parse(body);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100));
        }

        Assert.Fail(body);
        return JsonDocument.Parse("{}");
    }
}

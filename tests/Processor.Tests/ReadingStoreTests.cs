using Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Processor.Tests;

public sealed class ReadingStoreTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly DateTimeOffset IngestedAt = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task NewMessage_IsStored()
    {
        await using var provider = await CreateDatabaseAsync(postgres.Container.GetConnectionString());
        var store = CreateStore(provider);
        var message = Sample($"Kitchen:energy:{Guid.NewGuid():N}");

        var save = await store.SaveAsync(message, CancellationToken.None);

        Assert.Equal(ReadingSaveResult.Stored, save.Result);
        Assert.NotNull(save.Reading);
        Assert.Equal(message.SourceId, save.Reading.SourceId);
        Assert.Equal(message.Value, save.Reading.Value);
        Assert.Equal(1, await CountAsync(provider, message.SourceId));
    }

    [Fact]
    public async Task SameSourceAndIngestedAt_IsDuplicate()
    {
        await using var provider = await CreateDatabaseAsync(postgres.Container.GetConnectionString());
        var store = CreateStore(provider);
        var first = Sample($"Hall:motion:{Guid.NewGuid():N}");
        var second = first with { MessageId = Guid.NewGuid() };

        var stored = await store.SaveAsync(first, CancellationToken.None);
        var duplicate = await store.SaveAsync(second, CancellationToken.None);

        Assert.Equal(ReadingSaveResult.Stored, stored.Result);
        Assert.Equal(ReadingSaveResult.Duplicate, duplicate.Result);
        Assert.Null(duplicate.Reading);
        Assert.Equal(1, await CountAsync(provider, first.SourceId));
    }

    [Fact]
    public async Task ValueTooLongForColumn_IsRejected()
    {
        await using var provider = await CreateDatabaseAsync(postgres.Container.GetConnectionString());
        var store = CreateStore(provider);
        var message = Sample(new string('s', 300));

        var save = await store.SaveAsync(message, CancellationToken.None);

        Assert.Equal(ReadingSaveResult.Rejected, save.Result);
        Assert.Null(save.Reading);
        Assert.Equal(0, await CountAsync(provider, message.SourceId));
    }

    [Fact]
    public async Task UnreachablePostgres_IsUnavailable()
    {
        await using var provider = CreateProvider(
            "Host=127.0.0.1;Port=1;Database=midminus;Username=midminus;Password=change-me;Timeout=1");
        var store = CreateStore(provider);

        var save = await store.SaveAsync(Sample("Office:energy"), CancellationToken.None);

        Assert.Equal(ReadingSaveResult.Unavailable, save.Result);
        Assert.Null(save.Reading);
    }

    [Fact]
    public async Task CancelledSave_Throws()
    {
        await using var provider = await CreateDatabaseAsync(postgres.Container.GetConnectionString());
        var store = CreateStore(provider);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => store.SaveAsync(Sample($"Garage:energy:{Guid.NewGuid():N}"), cancelled.Token));
    }

    private static ReadingStore CreateStore(ServiceProvider provider) =>
        new(provider.GetRequiredService<IDbContextFactory<ReadingsDbContext>>(), NullLogger<ReadingStore>.Instance);

    private async Task<ServiceProvider> CreateDatabaseAsync(string connectionString)
    {
        var provider = CreateProvider(connectionString);
        await using var db = await provider.GetRequiredService<IDbContextFactory<ReadingsDbContext>>().CreateDbContextAsync();
        await db.Database.MigrateAsync();
        return provider;
    }

    private static ServiceProvider CreateProvider(string connectionString)
    {
        var services = new ServiceCollection();
        services.AddDbContextFactory<ReadingsDbContext>(options => options.UseNpgsql(connectionString));
        return services.BuildServiceProvider();
    }

    private static async Task<int> CountAsync(ServiceProvider provider, string sourceId)
    {
        await using var db = await provider.GetRequiredService<IDbContextFactory<ReadingsDbContext>>().CreateDbContextAsync();
        return await db.Readings.CountAsync(row => row.SourceId == sourceId);
    }

    private static RawReadingMessage Sample(string sourceId) => new(
        MessageId: Guid.NewGuid(),
        IngestedAt: IngestedAt,
        SourceId: sourceId,
        Location: "Kitchen",
        Type: "energy",
        Value: 12.5m,
        Unit: null,
        RawPayload: null);
}

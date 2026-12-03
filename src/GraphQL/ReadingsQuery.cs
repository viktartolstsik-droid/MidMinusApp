using HotChocolate.Data;
using HotChocolate.Types;
using Microsoft.EntityFrameworkCore;

namespace GraphQL;

public sealed class ReadingsQuery
{
    [UsePaging(MaxPageSize = 100, DefaultPageSize = 20, IncludeTotalCount = true)]
    [UseProjection]
    [UseFiltering]
    [UseSorting]
    public IQueryable<Reading> GetReadings(ReadingsDbContext db) => db.Readings;

    public Task<Reading?> GetLatestReading(
        string location,
        string? type,
        ReadingsDbContext db,
        CancellationToken cancellationToken)
    {
        var query = db.Readings.Where(row => row.Location == location);
        if (type is not null)
        {
            query = query.Where(row => row.Type == type);
        }

        return query
            .OrderByDescending(row => row.IngestedAt)
            .ThenByDescending(row => row.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<IReadOnlyList<TimeAggregation>> GetAggregationsByTime(
        DateTimeOffset from,
        DateTimeOffset to,
        ReadingsDbContext db,
        CancellationToken cancellationToken,
        string? location = null,
        string? type = null,
        TimeBucket bucket = TimeBucket.Hour)
    {
        var rows = InWindow(db, from, to, location, type);
        var grouped = bucket switch
        {
            TimeBucket.Hour => ByTime(rows, "hour"),
            TimeBucket.Day => ByTime(rows, "day"),
            _ => throw new ArgumentOutOfRangeException(nameof(bucket), bucket, "Unknown time bucket."),
        };

        return ToListAsync(grouped, cancellationToken);
    }

    public Task<IReadOnlyList<LocationAggregation>> GetAggregationsByLocation(
        DateTimeOffset from,
        DateTimeOffset to,
        ReadingsDbContext db,
        CancellationToken cancellationToken,
        string? type = null)
    {
        var rows = InWindow(db, from, to, location: null, type);
        var grouped = rows
            .GroupBy(row => row.Location)
            .Select(group => new LocationAggregation
            {
                Location = group.Key,
                Avg = group.Average(row => (decimal?)row.Value),
                Min = group.Min(row => (decimal?)row.Value),
                Max = group.Max(row => (decimal?)row.Value),
                Count = group.Count(),
                LatestAt = group.Max(row => (DateTimeOffset?)row.IngestedAt),
                LatestValue = group
                    .OrderByDescending(row => row.IngestedAt)
                    .ThenByDescending(row => row.Id)
                    .Select(row => (decimal?)row.Value)
                    .FirstOrDefault(),
            })
            .OrderBy(row => row.Location);

        return ToListAsync(grouped, cancellationToken);
    }

    public Task<IReadOnlyList<TypeAggregation>> GetAggregationsByType(
        DateTimeOffset from,
        DateTimeOffset to,
        ReadingsDbContext db,
        CancellationToken cancellationToken,
        string? location = null)
    {
        var rows = InWindow(db, from, to, location, type: null);
        var grouped = rows
            .GroupBy(row => row.Type)
            .Select(group => new TypeAggregation
            {
                Type = group.Key,
                Avg = group.Average(row => (decimal?)row.Value),
                Min = group.Min(row => (decimal?)row.Value),
                Max = group.Max(row => (decimal?)row.Value),
                Count = group.Count(),
                LatestAt = group.Max(row => (DateTimeOffset?)row.IngestedAt),
                LatestValue = group
                    .OrderByDescending(row => row.IngestedAt)
                    .ThenByDescending(row => row.Id)
                    .Select(row => (decimal?)row.Value)
                    .FirstOrDefault(),
            })
            .OrderBy(row => row.Type);

        return ToListAsync(grouped, cancellationToken);
    }

    private static IQueryable<Reading> InWindow(
        ReadingsDbContext db,
        DateTimeOffset from,
        DateTimeOffset to,
        string? location,
        string? type)
    {
        var query = db.Readings.Where(row => row.IngestedAt >= from && row.IngestedAt <= to);
        if (location is not null)
        {
            query = query.Where(row => row.Location == location);
        }

        if (type is not null)
        {
            query = query.Where(row => row.Type == type);
        }

        return query;
    }

    private static IQueryable<TimeAggregation> ByTime(IQueryable<Reading> rows, string bucket) =>
        rows
            .GroupBy(row => new
            {
                BucketStart = ReadingsDbContext.TruncateIngestedAt(bucket, row.IngestedAt, "UTC"),
                row.Location,
                row.Type,
            })
            .Select(group => new TimeAggregation
            {
                BucketStart = group.Key.BucketStart,
                Location = group.Key.Location,
                Type = group.Key.Type,
                Avg = group.Average(row => (decimal?)row.Value),
                Min = group.Min(row => (decimal?)row.Value),
                Max = group.Max(row => (decimal?)row.Value),
                Count = group.Count(),
            })
            .OrderBy(row => row.BucketStart)
            .ThenBy(row => row.Location)
            .ThenBy(row => row.Type);

    private static async Task<IReadOnlyList<T>> ToListAsync<T>(
        IQueryable<T> query,
        CancellationToken cancellationToken) =>
        await query.ToListAsync(cancellationToken);
}

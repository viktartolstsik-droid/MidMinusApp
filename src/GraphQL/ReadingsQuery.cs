using HotChocolate;
using HotChocolate.Data;
using HotChocolate.Types;
using Microsoft.EntityFrameworkCore;

namespace GraphQL;

public sealed class ReadingsQuery
{
    public const string FromAfterToMessage = "from must not be after to.";

    public static readonly TimeSpan MaxHourWindow = TimeSpan.FromDays(31);

    public static readonly TimeSpan MaxDayWindow = TimeSpan.FromDays(366);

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

    public Task<List<TimeAggregation>> GetAggregationsByTime(
        DateTimeOffset from,
        DateTimeOffset to,
        ReadingsDbContext db,
        CancellationToken cancellationToken,
        string? location = null,
        string? type = null,
        TimeBucket bucket = TimeBucket.Hour)
    {
        var max = bucket switch
        {
            TimeBucket.Hour => MaxHourWindow,
            TimeBucket.Day => MaxDayWindow,
            _ => throw new ArgumentOutOfRangeException(nameof(bucket), bucket, "Unknown time bucket."),
        };
        var rows = InWindow(db, from, to, location, type, max);
        var grouped = bucket switch
        {
            TimeBucket.Hour => ByTime(rows, "hour"),
            TimeBucket.Day => ByTime(rows, "day"),
            _ => throw new ArgumentOutOfRangeException(nameof(bucket), bucket, "Unknown time bucket."),
        };

        return grouped.ToListAsync(cancellationToken);
    }

    public Task<List<LocationAggregation>> GetAggregationsByLocation(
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

        return grouped.ToListAsync(cancellationToken);
    }

    public Task<List<TypeAggregation>> GetAggregationsByType(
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

        return grouped.ToListAsync(cancellationToken);
    }

    private static IQueryable<Reading> InWindow(
        ReadingsDbContext db,
        DateTimeOffset from,
        DateTimeOffset to,
        string? location,
        string? type,
        TimeSpan? maxSpan = null)
    {
        var start = from.ToUniversalTime();
        var end = to.ToUniversalTime();
        if (start > end)
        {
            throw new GraphQLException(FromAfterToMessage);
        }

        if (maxSpan is TimeSpan limit && end - start > limit)
        {
            throw new GraphQLException($"Window must not exceed {limit.TotalDays:0} days.");
        }

        var query = db.Readings.Where(row => row.IngestedAt >= start && row.IngestedAt <= end);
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
}

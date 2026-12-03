using System.Globalization;
using System.Text;
using HotChocolate;
using Microsoft.EntityFrameworkCore;

namespace GraphQL;

public sealed class ReadingReads
{
    public async Task<ReadingPage> GetReadingPage(
        ReadingsDbContext db,
        string? location,
        string? type,
        DateTimeOffset? from,
        DateTimeOffset? to,
        int limit,
        string? after,
        CancellationToken cancellationToken)
    {
        if (limit is < 1 or > ReadingsRegistration.MaxPageSize)
        {
            throw new ReadingRequestException(
                $"limit must be between 1 and {ReadingsRegistration.MaxPageSize}.");
        }

        DateTimeOffset? afterAt = null;
        var afterId = Guid.Empty;
        if (!string.IsNullOrWhiteSpace(after))
        {
            if (!ReadingCursor.TryDecode(after, out var ingestedAt, out afterId))
            {
                throw new ReadingRequestException("after is not a cursor.");
            }

            afterAt = ingestedAt;
        }

        var filtered = Filtered(db, location, type, from, to);
        var total = await filtered.CountAsync(cancellationToken);
        var page = filtered;
        if (afterAt is DateTimeOffset cursorAt)
        {
            page = page.Where(row =>
                row.IngestedAt < cursorAt
                || (row.IngestedAt == cursorAt && ReadingsDbContext.IdLessThan(row.Id, afterId)));
        }

        var rows = await page
            .OrderByDescending(row => row.IngestedAt)
            .ThenByDescending(row => row.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken);
        var hasNext = rows.Count > limit;
        if (hasNext)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        var last = rows.Count == 0 ? null : rows[^1];
        return new ReadingPage
        {
            Nodes = rows.Select(ReadingItem.From).ToList(),
            TotalCount = total,
            PageInfo = new ReadingPageInfo
            {
                HasNextPage = hasNext,
                EndCursor = last is null ? null : ReadingCursor.Encode(last.IngestedAt, last.Id),
            },
        };
    }

    public async Task<List<ReadingItem>> GetLatestReadings(
        ReadingsDbContext db,
        string? location,
        string? type,
        CancellationToken cancellationToken)
    {
        var rows = Filtered(db, location, type, from: null, to: null);
        var newestAt = Filtered(db, location, type, from: null, to: null)
            .GroupBy(row => new { row.Location, row.Type })
            .Select(group => new
            {
                group.Key.Location,
                group.Key.Type,
                IngestedAt = group.Max(row => row.IngestedAt),
            });
        var latest =
            from row in rows
            join max in newestAt
                on new { row.Location, row.Type, row.IngestedAt }
                equals new { max.Location, max.Type, max.IngestedAt }
            orderby row.Location, row.Type
            select row;

        return (await latest.ToListAsync(cancellationToken)).Select(ReadingItem.From).ToList();
    }

    private static IQueryable<Reading> Filtered(
        ReadingsDbContext db,
        string? location,
        string? type,
        DateTimeOffset? from,
        DateTimeOffset? to)
    {
        var start = from?.ToUniversalTime();
        var end = to?.ToUniversalTime();
        if (start > end)
        {
            throw new GraphQLException(ReadingsQuery.FromAfterToMessage);
        }

        IQueryable<Reading> query = db.Readings.AsNoTracking();
        if (start is DateTimeOffset fromUtc)
        {
            query = query.Where(row => row.IngestedAt >= fromUtc);
        }

        if (end is DateTimeOffset toUtc)
        {
            query = query.Where(row => row.IngestedAt <= toUtc);
        }

        if (!string.IsNullOrWhiteSpace(location))
        {
            query = query.Where(row => row.Location == location);
        }

        if (!string.IsNullOrWhiteSpace(type))
        {
            query = query.Where(row => row.Type == type);
        }

        return query;
    }
}

public sealed class ReadingRequestException(string message) : Exception(message);

public sealed class ReadingPage
{
    public IReadOnlyList<ReadingItem> Nodes { get; init; } = [];

    public ReadingPageInfo PageInfo { get; init; } = new();

    public int TotalCount { get; init; }
}

public sealed class ReadingPageInfo
{
    public bool HasNextPage { get; init; }

    public string? EndCursor { get; init; }
}

public sealed class ReadingItem
{
    public Guid Id { get; init; }

    public string SourceId { get; init; } = string.Empty;

    public string Location { get; init; } = string.Empty;

    public string Type { get; init; } = string.Empty;

    public decimal Value { get; init; }

    public string? Unit { get; init; }

    public DateTimeOffset IngestedAt { get; init; }

    public static ReadingItem From(Reading row) => new()
    {
        Id = row.Id,
        SourceId = row.SourceId,
        Location = row.Location,
        Type = row.Type,
        Value = row.Value,
        Unit = row.Unit,
        IngestedAt = row.IngestedAt,
    };
}

internal static class ReadingCursor
{
    public static string Encode(DateTimeOffset ingestedAt, Guid id)
    {
        var text = $"{ingestedAt.ToUniversalTime().UtcTicks:x16}{id:N}";
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
    }

    public static bool TryDecode(string value, out DateTimeOffset ingestedAt, out Guid id)
    {
        ingestedAt = default;
        id = default;
        try
        {
            var text = Encoding.UTF8.GetString(Convert.FromBase64String(value));
            if (text.Length != 48
                || !long.TryParse(text[..16], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var ticks)
                || ticks < DateTimeOffset.MinValue.UtcTicks
                || ticks > DateTimeOffset.MaxValue.UtcTicks
                || !Guid.TryParseExact(text[16..], "N", out id))
            {
                return false;
            }

            ingestedAt = new DateTimeOffset(ticks, TimeSpan.Zero);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }
}

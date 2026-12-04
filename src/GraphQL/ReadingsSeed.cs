using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace GraphQL;

internal static class ReadingsSeed
{
    public static readonly string[] Locations = ["kitchen", "hall", "office"];

    public static readonly string[] Types =
    [
        "energy",
        "motion",
        "air_quality.co2",
        "air_quality.pm25",
        "air_quality.humidity",
    ];

    public static readonly DateTimeOffset EarlierAt = new(2026, 3, 2, 8, 0, 0, TimeSpan.Zero);

    public static readonly DateTimeOffset LaterAt = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset[] Times = [EarlierAt, LaterAt];

    public static int Count => Locations.Length * Types.Length * Times.Length;

    public static IReadOnlyList<Reading> CreateRows()
    {
        var rows = new List<Reading>(Count);
        foreach (var location in Locations)
        {
            foreach (var type in Types)
            {
                foreach (var ingestedAt in Times)
                {
                    rows.Add(new Reading
                    {
                        Id = Guid.NewGuid(),
                        SourceId = $"{location}:{type}",
                        Location = location,
                        Type = type,
                        Value = DemoValue(location, type, ingestedAt),
                        Unit = null,
                        IngestedAt = ingestedAt,
                        CreatedAt = ingestedAt,
                    });
                }
            }
        }

        return rows;
    }

    public static async Task<int> InsertMissingAsync(ReadingsDbContext db, CancellationToken cancellationToken)
    {
        var rows = CreateRows();
        var sourceIds = rows.Select(row => row.SourceId).Distinct().ToArray();
        var stored = await db.Readings
            .Where(row => sourceIds.Contains(row.SourceId))
            .Select(row => new { row.SourceId, row.IngestedAt })
            .ToListAsync(cancellationToken);
        var present = stored.Select(row => (row.SourceId, row.IngestedAt)).ToHashSet();
        var missing = rows.Where(row => !present.Contains((row.SourceId, row.IngestedAt))).ToList();
        if (missing.Count == 0)
        {
            return 0;
        }

        db.Readings.AddRange(missing);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniquePair(ex))
        {
            db.ChangeTracker.Clear();
            throw;
        }

        return missing.Count;
    }

    public static bool ShouldRetry(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is TimeoutException || current is NpgsqlException { IsTransient: true })
            {
                return true;
            }

            if (current is PostgresException postgres
                && postgres.SqlState is PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.UndefinedTable)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsUniquePair(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres
                && postgres.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return true;
            }
        }

        return false;
    }

    private static decimal DemoValue(string location, string type, DateTimeOffset ingestedAt)
    {
        var place = location switch
        {
            "kitchen" => 0,
            "hall" => 1,
            _ => 2,
        };
        var later = ingestedAt == LaterAt ? 1 : 0;
        return type switch
        {
            "motion" => later,
            "energy" => 10.5m + place + later,
            "air_quality.co2" => 600 + (place * 50) + (later * 10),
            "air_quality.pm25" => 8.25m + place + later,
            _ => 40 + (place * 3) + later,
        };
    }
}

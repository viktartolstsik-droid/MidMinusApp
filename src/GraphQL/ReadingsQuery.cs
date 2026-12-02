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
}

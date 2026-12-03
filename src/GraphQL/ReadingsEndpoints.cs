using HotChocolate;
using Microsoft.EntityFrameworkCore;

namespace GraphQL;

public static class ReadingsEndpoints
{
    public static WebApplication MapReadingsApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        api.WithRequestTimeout(ReadingsRegistration.ExecutionTimeout);
        api.MapGet("/readings", Readings);
        api.MapGet("/readings/latest", Latest);
        api.MapGet("/aggregations/by-location", ByLocation);
        api.MapGet("/aggregations/by-type", ByType);
        return app;
    }

    private static Task<IResult> Readings(
        IDbContextFactory<ReadingsDbContext> factory,
        CancellationToken cancellationToken,
        string? location,
        string? type,
        DateTimeOffset? from,
        DateTimeOffset? to,
        int? limit,
        string? after) =>
        Execute(async () =>
        {
            await using var db = await factory.CreateDbContextAsync(cancellationToken);
            var page = await new ReadingReads().GetReadingPage(
                db,
                location,
                type,
                from,
                to,
                limit ?? ReadingsRegistration.DefaultPageSize,
                after,
                cancellationToken);
            return Results.Ok(page);
        });

    private static Task<IResult> Latest(
        IDbContextFactory<ReadingsDbContext> factory,
        CancellationToken cancellationToken,
        string? location,
        string? type) =>
        Execute(async () =>
        {
            await using var db = await factory.CreateDbContextAsync(cancellationToken);
            var rows = await new ReadingReads().GetLatestReadings(db, location, type, cancellationToken);
            return Results.Ok(rows);
        });

    private static Task<IResult> ByLocation(
        IDbContextFactory<ReadingsDbContext> factory,
        CancellationToken cancellationToken,
        DateTimeOffset? from,
        DateTimeOffset? to,
        string? type) =>
        Aggregation(from, to, (db, start, end) => new ReadingsQuery().GetAggregationsByLocation(
            start,
            end,
            db,
            cancellationToken,
            type), factory, cancellationToken);

    private static Task<IResult> ByType(
        IDbContextFactory<ReadingsDbContext> factory,
        CancellationToken cancellationToken,
        DateTimeOffset? from,
        DateTimeOffset? to,
        string? location) =>
        Aggregation(from, to, (db, start, end) => new ReadingsQuery().GetAggregationsByType(
            start,
            end,
            db,
            cancellationToken,
            location), factory, cancellationToken);

    private static Task<IResult> Aggregation<T>(
        DateTimeOffset? from,
        DateTimeOffset? to,
        Func<ReadingsDbContext, DateTimeOffset, DateTimeOffset, Task<T>> query,
        IDbContextFactory<ReadingsDbContext> factory,
        CancellationToken cancellationToken)
    {
        if (from is null || to is null)
        {
            return Task.FromResult(BadRequest("from and to are required."));
        }

        return Execute(async () =>
        {
            var start = from.Value.ToUniversalTime();
            var end = to.Value.ToUniversalTime();
            if (end - start > ReadingsQuery.MaxDayWindow)
            {
                throw new GraphQLException(
                    $"Window must not exceed {ReadingsQuery.MaxDayWindow.TotalDays:0} days.");
            }

            await using var db = await factory.CreateDbContextAsync(cancellationToken);
            var rows = await query(db, from.Value, to.Value);
            return Results.Ok(rows);
        });
    }

    private static async Task<IResult> Execute(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (ReadingRequestException exception)
        {
            return BadRequest(exception.Message);
        }
        catch (GraphQLException exception)
        {
            return BadRequest(exception.Message);
        }
    }

    private static IResult BadRequest(string message) =>
        Results.Text(message, statusCode: StatusCodes.Status400BadRequest);
}

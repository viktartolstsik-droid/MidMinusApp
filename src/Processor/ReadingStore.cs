using Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Processor;

public enum ReadingSaveResult
{
    Stored,
    Duplicate,
    Unavailable,
    Rejected,
}

public readonly record struct ReadingSave(ReadingSaveResult Result, Reading? Reading);

public sealed class ReadingStore(IDbContextFactory<ReadingsDbContext> contexts, ILogger<ReadingStore> logger)
{
    public async Task<ReadingSave> SaveAsync(RawReadingMessage message, CancellationToken cancellationToken)
    {
        try
        {
            await using var db = await contexts.CreateDbContextAsync(cancellationToken);
            var reading = new Reading
            {
                SourceId = message.SourceId,
                Location = message.Location,
                Type = message.Type,
                Value = message.Value,
                Unit = message.Unit,
                IngestedAt = message.IngestedAt.ToUniversalTime(),
            };
            db.Readings.Add(reading);
            await db.SaveChangesAsync(cancellationToken);
            return new ReadingSave(ReadingSaveResult.Stored, reading);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsDuplicate(ex))
        {
            return new ReadingSave(ReadingSaveResult.Duplicate, null);
        }
        catch (Exception ex) when (IsUnavailable(ex))
        {
            return new ReadingSave(ReadingSaveResult.Unavailable, null);
        }
        catch (DbUpdateException ex)
        {
            // A constraint the message can never satisfy must not be retried until the delivery limit.
            logger.LogWarning(
                ex,
                "Rejected reading messageId {MessageId} sourceId {SourceId}",
                message.MessageId,
                message.SourceId);
            return new ReadingSave(ReadingSaveResult.Rejected, null);
        }
    }

    private static bool IsDuplicate(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres
                && postgres.SqlState == PostgresErrorCodes.UniqueViolation
                && postgres.ConstraintName == "uq_readings_source_ingested")
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsUnavailable(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is TimeoutException || current is NpgsqlException { IsTransient: true })
            {
                return true;
            }
        }

        return false;
    }
}

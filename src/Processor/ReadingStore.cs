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

public sealed class ReadingStore(IDbContextFactory<ReadingsDbContext> contexts, ILogger<ReadingStore> logger)
{
    public async Task<ReadingSaveResult> SaveAsync(RawReadingMessage message, CancellationToken cancellationToken)
    {
        try
        {
            await using var db = await contexts.CreateDbContextAsync(cancellationToken);
            db.Readings.Add(new Reading
            {
                SourceId = message.SourceId,
                Location = message.Location,
                Type = message.Type,
                Value = message.Value,
                Unit = message.Unit,
                IngestedAt = message.IngestedAt.ToUniversalTime(),
            });
            await db.SaveChangesAsync(cancellationToken);
            return ReadingSaveResult.Stored;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsDuplicate(ex))
        {
            return ReadingSaveResult.Duplicate;
        }
        catch (Exception ex) when (IsUnavailable(ex))
        {
            return ReadingSaveResult.Unavailable;
        }
        catch (DbUpdateException ex)
        {
            // A constraint the message can never satisfy must not be retried until the delivery limit.
            logger.LogWarning(
                ex,
                "Rejected reading messageId {MessageId} sourceId {SourceId}",
                message.MessageId,
                message.SourceId);
            return ReadingSaveResult.Rejected;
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

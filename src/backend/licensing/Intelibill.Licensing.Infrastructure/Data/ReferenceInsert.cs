using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Data;

/// <summary>Retry only a collision on this record's display code, preserving all outer transaction fences.</summary>
internal static class ReferenceInsert
{

    internal static async Task<T> RunAsync<T>(
        LicensingDbContext db,
        string table,
        Func<Task<T>> insert,
        CancellationToken ct,
        string[]? replayConstraints = null)
    {
        var tx = db.Database.CurrentTransaction ?? throw new InvalidOperationException("Reference allocation requires a transaction.");
        const string savepoint = "allocate_reference";
        await tx.CreateSavepointAsync(savepoint, ct);
        for (var attempts = 1; ; attempts++)
        {
            try
            {
                var result = await insert();
                await tx.ReleaseSavepointAsync(savepoint, ct);
                return result;
            }
            catch (Exception error) when (UniqueViolation(error) is { } unique
                    && replayConstraints is not null
                    && Array.IndexOf(replayConstraints, unique.ConstraintName) >= 0)
            {
                await tx.RollbackToSavepointAsync(savepoint, ct);
                DetachFailedInsert(error, table);
                await tx.ReleaseSavepointAsync(savepoint, ct);
                return default!;
            }
            catch (Exception error) when (attempts < 8
                    && UniqueViolation(error) is { } unique
                    && unique.ConstraintName == table + "_business_reference_key")
            {
                await tx.RollbackToSavepointAsync(savepoint, ct);
                DetachFailedInsert(error, table);
            }
        }
    }

    private static PostgresException? UniqueViolation(Exception error) =>
        error switch
        {
            PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgres => postgres,
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgres } => postgres,
            _ => null,
        };

    private static void DetachFailedInsert(Exception error, string table)
    {
        if (error is not DbUpdateException update)
        {
            return;
        }
        // Only the failed Added row is discarded; unrelated tracked work must survive a reference retry.
        foreach (var entry in update.Entries
            .Where(
                entry => entry.State == EntityState.Added
                && entry.Metadata.GetTableName() == table))
        {
            entry.State = EntityState.Detached;
        }
    }

}

using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Data;

/// <summary>Retry only a collision on this record's display code, preserving all outer transaction fences.</summary>
internal static class ReferenceInsert
{
    internal static async Task<T> RunAsync<T>(LicensingDbContext db, string table,
        Func<Task<T>> insert, CancellationToken ct, string[]? replayConstraints = null)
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
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation &&
                replayConstraints is not null && Array.IndexOf(replayConstraints, e.ConstraintName) >= 0)
            {
                await tx.RollbackToSavepointAsync(savepoint, ct);
                await tx.ReleaseSavepointAsync(savepoint, ct);
                return default!;
            }
            catch (PostgresException e) when (attempts < 8 && e.SqlState == PostgresErrorCodes.UniqueViolation &&
                e.ConstraintName == table + "_business_reference_key")
            {
                await tx.RollbackToSavepointAsync(savepoint, ct);
            }
        }
    }
}

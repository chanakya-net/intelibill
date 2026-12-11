using Microsoft.EntityFrameworkCore;

namespace Intelibill.Shared.Web.Persistence;

public static class PostgresAdvisoryLocks
{
    public static Task<int> AcquireAdvisoryXactLockAsync(this DbContext db, long key, CancellationToken cancellationToken)
    {
        PostgresTransactions.RequireTransaction(db);
        // Raw SQL reason: EF cannot express PostgreSQL transaction-scoped advisory locks; the lock key is always parameterized.
        return db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({key})", cancellationToken);
    }

    public static Task<int> AcquireHashedAdvisoryXactLockAsync(this DbContext db, string key, CancellationToken cancellationToken)
    {
        PostgresTransactions.RequireTransaction(db);
        ArgumentNullException.ThrowIfNull(key);
        // Raw SQL reason: Hash text in PostgreSQL with seed zero to preserve existing advisory-lock keys across service instances.
        return db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
    }
}

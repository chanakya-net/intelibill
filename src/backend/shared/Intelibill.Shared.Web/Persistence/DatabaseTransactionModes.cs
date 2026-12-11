using Microsoft.EntityFrameworkCore;

namespace Intelibill.Shared.Web.Persistence;

public static class DatabaseTransactionModes
{

    public static Task<int> SetReadOnlyAsync(this DbContext db, CancellationToken cancellationToken)
    {
        PostgresTransactions.RequireTransaction(db);
        // Raw SQL reason: PostgreSQL read-only mode must precede every read in the caller's existing snapshot transaction.
        return db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
    }

    public static Task<int> CheckDeferredConstraintsAsync(this DbContext db, CancellationToken cancellationToken)
    {
        PostgresTransactions.RequireTransaction(db);
        // Raw SQL reason: Check PostgreSQL deferred constraints at the original pre-publication boundary, not at a later commit.
        return db.Database.ExecuteSqlRawAsync("SET CONSTRAINTS ALL IMMEDIATE", cancellationToken);
    }
}

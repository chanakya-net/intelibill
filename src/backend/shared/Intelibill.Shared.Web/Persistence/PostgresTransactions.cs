using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Intelibill.Shared.Web.Persistence;

internal static class PostgresTransactions
{
    internal static IDbContextTransaction RequireTransaction(DbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Database.CurrentTransaction
            ?? throw new InvalidOperationException("Transaction-local PostgreSQL primitives require an explicit transaction.");
    }
}

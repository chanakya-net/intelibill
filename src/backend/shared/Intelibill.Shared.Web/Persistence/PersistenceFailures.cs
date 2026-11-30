using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Intelibill.Shared.Web.Persistence;

public static class PersistenceFailures
{
    // EF used to rethrow transient provider failures outside DbUpdateException. Keep them out
    // of per-item savepoint recovery so the caller retries the transaction.
    public static bool IsNonTransientWriteFailure(Exception exception) =>
        exception is DbUpdateException && !ExecutionStrategy.CallOnWrappedException(
            exception,
            static cause => cause is DbException { IsTransient: true } or TimeoutException);

    // Npgsql 11 also wraps transaction serialization failures and deadlocks in DbUpdateConcurrencyException.
    // Those failures require the transaction's retry policy, not a reload of stale entity entries.
    public static DbUpdateConcurrencyException? GetRowConflict(Exception exception) =>
        exception is DbUpdateConcurrencyException
        {
            InnerException: not DbException { SqlState: "40001" or "40P01" }
        } conflict ? conflict : null;
}

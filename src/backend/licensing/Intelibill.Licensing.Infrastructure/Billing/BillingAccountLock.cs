using Intelibill.Shared.Web.Persistence;
using Npgsql;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal static class BillingAccountLock
{
    internal static async Task TakeAsync(LicensingDbContext db, Guid account, CancellationToken ct)
    {
        await db.SetLockTimeoutAsync(LockWait.Brief, ct);
        await db.AcquireHashedAdvisoryXactLockAsync(Key(account), ct);
    }

    internal static async Task TakeSharedAsync(LicensingDbContext db, Guid account, CancellationToken ct)
    {
        await db.SetLockTimeoutAsync(LockWait.Brief, ct);
        // Raw SQL reason: PostgreSQL advisory locking preserves the existing key, lock mode and transaction or session lifetime.
        await db.Database.ExecuteSqlAsync($"""
            SELECT pg_advisory_xact_lock_shared(hashtextextended({Key(account)}, 0))
            """, ct);
    }

    // SMTP needs a durable Sending commit before DATA. Pin the same physical session across that commit.
    internal static async Task<IAsyncDisposable?> TryPinSharedAsync(LicensingDbContext db, Guid account, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            // Raw SQL reason: PostgreSQL advisory locking preserves the existing key, lock mode and transaction or session lifetime.
            var taken = await db.Database.SqlQuery<bool>($"""
                SELECT pg_try_advisory_lock_shared(hashtextextended({Key(account)}, 0)) AS "Value"
                """).SingleAsync(ct);
            if (taken)
            {
                return new PinnedLock(db, account);
            }
        }
        catch
        {
            // Cancellation can race the server reply after acquisition.
            NpgsqlConnection.ClearPool((NpgsqlConnection)db.Database.GetDbConnection());
            await db.Database.CloseConnectionAsync();
            throw;
        }
        await db.Database.CloseConnectionAsync();
        return null;
    }

    private static string Key(Guid account) => "b" + account.ToString("D");

    // Release runs after the guarded SMTP handoff, so it never throws: the caller still has to record the reply.
    // A session that died already lost its lock server-side; an unlock that fails on a live session keeps that
    // connection out of the pool instead.
    private sealed class PinnedLock(LicensingDbContext db, Guid account) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                // Raw SQL reason: PostgreSQL advisory locking preserves the existing key, lock mode and transaction or session lifetime.
                await db.Database.SqlQuery<bool>($"""
                    SELECT pg_advisory_unlock_shared(hashtextextended({Key(account)}, 0)) AS "Value"
                    """).SingleAsync(cleanup.Token);
            }
            catch (Exception error) when (error is NpgsqlException or InvalidOperationException or OperationCanceledException)
            {
                NpgsqlConnection.ClearPool((NpgsqlConnection)db.Database.GetDbConnection());
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }
    }
}

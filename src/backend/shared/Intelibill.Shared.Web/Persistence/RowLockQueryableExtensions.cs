using Microsoft.EntityFrameworkCore;

namespace Intelibill.Shared.Web.Persistence;

/// <summary>
/// PostgreSQL row locks for entity queries. Register <see cref="RowLockCommandInterceptor"/> on the context.
/// Use simple SELECTs: PostgreSQL cannot lock aggregate, DISTINCT, grouped or set-operation results.
/// </summary>
public static class RowLockQueryableExtensions
{
    internal const string UpdateTag = "intelibill:lock:for-update";
    internal const string NoKeyUpdateTag = "intelibill:lock:for-no-key-update";
    internal const string ShareTag = "intelibill:lock:for-share";
    internal const string SkipLockedTag = "intelibill:lock:for-update-skip-locked";

    public static IQueryable<T> ForUpdate<T>(this IQueryable<T> query) => query.TagWith(UpdateTag);

    public static IQueryable<T> ForNoKeyUpdate<T>(this IQueryable<T> query) => query.TagWith(NoKeyUpdateTag);

    public static IQueryable<T> ForShare<T>(this IQueryable<T> query) => query.TagWith(ShareTag);

    public static IQueryable<T> ForUpdateSkipLocked<T>(this IQueryable<T> query) => query.TagWith(SkipLockedTag);

    /// <summary>
    /// Materialises a tagged entity query, then refreshes instances that were tracked before the lock.
    /// Lock order remains in the caller's query; no extra ordering, transaction or save is introduced here.
    /// </summary>
    public static async Task<List<TEntity>> LockListAsync<TEntity>(
        this IQueryable<TEntity> lockingQuery,
        DbContext db,
        CancellationToken cancellationToken)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(lockingQuery);
        PostgresTransactions.RequireTransaction(db);
        var tracked = TrackedEntities<TEntity>(db);
        var rows = await lockingQuery.AsTracking().ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            // Identity resolution keeps the old values when the lock query finds an already tracked row.
            if (tracked.Contains(row))
            {
                await db.Entry(row).ReloadAsync(cancellationToken);
            }
        }

        return rows;
    }

    public static async Task<TEntity?> LockSingleOrDefaultAsync<TEntity>(
        this IQueryable<TEntity> lockingQuery,
        DbContext db,
        CancellationToken cancellationToken)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(lockingQuery);
        PostgresTransactions.RequireTransaction(db);
        var tracked = TrackedEntities<TEntity>(db);
        var row = (await lockingQuery.AsTracking().ToListAsync(cancellationToken)).SingleOrDefault();
        if (row is not null && tracked.Contains(row))
        {
            await db.Entry(row).ReloadAsync(cancellationToken);
        }

        return row;
    }

    private static HashSet<TEntity> TrackedEntities<TEntity>(DbContext db)
        where TEntity : class => db.ChangeTracker.Entries<TEntity>()
            .Select(entry => entry.Entity)
            .ToHashSet<TEntity>(ReferenceEqualityComparer.Instance);
}

using Intelibill.Licensing.Application.Notifications;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Notifications;

/// <summary>
/// One fixed window in <c>bootstrap_rate_buckets</c>: 60 contact proof confirmations a minute across all replicas.
/// A database row holds no timer, so a stopped host leaves nothing running.
/// </summary>
internal sealed class PostgresContactProofBudget(LicensingDbContext context) : IContactProofBudget
{
    internal const int BucketId = 6;
    private const int Limit = 60;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    public async Task<DateTimeOffset?> TakeAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.SetLockTimeoutAsync(LockWait.Brief, cancellationToken);
        var next = now + Window;
        // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
        var rows = await context.Database.SqlQuery<DateTimeOffset?>($"""
            INSERT INTO public.bootstrap_rate_buckets (id, window_ends_at, attempts)
            VALUES ({BucketId}, {next}, 1)
            ON CONFLICT (id) DO UPDATE SET
                window_ends_at = CASE WHEN bootstrap_rate_buckets.window_ends_at <= {now}
                    THEN {next} ELSE bootstrap_rate_buckets.window_ends_at END,
                attempts = CASE WHEN bootstrap_rate_buckets.window_ends_at <= {now}
                    THEN 1 ELSE LEAST(bootstrap_rate_buckets.attempts + 1, {Limit + 1}) END
            RETURNING CASE WHEN attempts > {Limit} THEN window_ends_at END AS "Value"
            """).ToListAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return rows.Single();
    }
}

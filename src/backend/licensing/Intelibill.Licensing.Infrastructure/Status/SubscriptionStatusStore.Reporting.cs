using System.Data;
using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Status;

internal sealed partial class SubscriptionStatusStore
{
    private const int ReportingAttempts = 2;

    public async Task<ErrorOr<T>> InReportingTransactionAsync<T>(Func<CancellationToken, Task<ErrorOr<T>>> operation,
        CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
                await db.SetLockTimeoutAsync(LockWait.Brief, ct);
                var result = await operation(ct);
                if (!result.IsError)
                {
                    await transaction.CommitAsync(ct);
                }

                return result;
            }
            catch (Exception exception) when (Unwrap(exception) is { SqlState: PostgresErrorCodes.SerializationFailure }
                && attempt < ReportingAttempts)
            {
                // The snapshot predates a committed authority or fact change: discard it and reauthorize once.
                ct.ThrowIfCancellationRequested();
                db.ChangeTracker.Clear();
            }
            catch (Exception exception) when (exception is NpgsqlException or TimeoutException or InvalidOperationException
            { InnerException: NpgsqlException })
            {
                ct.ThrowIfCancellationRequested();
                LogUnavailable(logger, exception.GetType().Name);
                return Errors.Status.Unavailable;
            }
        }
    }

    private static PostgresException? Unwrap(Exception exception) =>
        exception as PostgresException ?? exception.InnerException as PostgresException;
}

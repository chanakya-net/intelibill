using Intelibill.Shared.Web.Persistence;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Expiry;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Infrastructure.Services.Expiry;

internal sealed class ExpiryPolicyFence(ApplicationDbContext db) : IExpiryPolicyFence
{

    public async Task<ErrorOr<Success>> AcquireAsync(Guid shopId, bool exclusive, CancellationToken ct)
    {
        var transaction = db.Database.CurrentTransaction ?? throw new InvalidOperationException(
            "Expiry policy fence requires a caller-owned transaction.");
        var previous = await db.ReadLockTimeoutAsync(ct);
        // A savepoint lets even a timed-out lock restore its caller's timeout without aborting the entire transaction.
        const string savepoint = "expiry_policy_fence";
        await transaction.CreateSavepointAsync(savepoint, ct);
        try
        {
            await db.SetLockTimeoutAsync(LockWait.Standard, ct);
            var rows = exclusive ? await db.ShopExpiryStates
                .Where(row => row.ShopId == shopId)
                .ForUpdate()
                .Select(row => row.ShopId)
                .ToListAsync(ct) : await db.ShopExpiryStates
                .Where(row => row.ShopId == shopId)
                .ForShare()
                .Select(row => row.ShopId)
                .ToListAsync(ct);
            await db.SetLocalConfigAsync("lock_timeout", previous, ct);
            await transaction.ReleaseSavepointAsync(savepoint, ct);
            return rows.Count == 1 ? Result.Success : Errors.Expiry.HistoryUnknown;
        }
        catch (Exception ex) when ((ex as PostgresException ?? ex.InnerException as PostgresException)?.SqlState == PostgresErrorCodes
            .LockNotAvailable)
        {
            await transaction.RollbackToSavepointAsync(savepoint, ct);
            await transaction.ReleaseSavepointAsync(savepoint, ct);
            return Errors.Expiry.PolicyBusy;
        }
    }
}

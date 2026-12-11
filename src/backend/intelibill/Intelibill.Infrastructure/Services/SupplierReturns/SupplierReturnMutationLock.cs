using Intelibill.Application.Features.SupplierReturns.Services;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Infrastructure.Services.SupplierReturns;

internal sealed class SupplierReturnMutationLock(ApplicationDbContext context) : ISupplierReturnMutationLock
{
    public Task<RowLockOutcome> LockAsync(
        Guid shopId,
        Guid supplierId,
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken) =>
        WithTimeoutAsync(() => LockSourceAsync(shopId, supplierId, ids, cancellationToken), cancellationToken);

    public Task<RowLockOutcome> LockReturnAsync(Guid shopId, Guid id, CancellationToken cancellationToken) =>
        WithTimeoutAsync(async () =>
        {
            var rows = await context
                .Set<Intelibill.Domain.Entities.SupplierReturn>()
                .Where(row => row.Id == id
                && row.ShopId == shopId)
                .ForNoKeyUpdate()
                .Select(row => row.Id)
                .ToListAsync(cancellationToken);
            return rows.Count == 0 ? RowLockOutcome.NotFound : RowLockOutcome.Acquired;
        }, cancellationToken);

    private async Task<RowLockOutcome> LockSourceAsync(Guid shopId, Guid supplierId, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var supplier = await context
            .Set<Intelibill.Domain.Entities.Supplier>()
            .Where(row => row.Id == supplierId
            && row.ShopId == shopId)
            .ForNoKeyUpdate()
            .Select(row => row.Id)
            .ToListAsync(ct);
        if (supplier.Count == 0)
        {
            return RowLockOutcome.NotFound;
        }

        if (ids.Count == 0)
        {
            return RowLockOutcome.Acquired;
        }

        var selected = ids.ToArray();
        // Resolve the receipt's current original after taking the supplier lock. Bill posting and void use the same order.
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        _ = await context.Database.SqlQuery<Guid>($"""
            SELECT bill.id AS "Value" FROM supplier_bills bill
            WHERE bill.shop_id = {shopId} AND bill.supplier_id = {supplierId} AND bill.id IN (
                SELECT receipt.supplier_bill_id FROM purchase_receipt_values receipt
                WHERE receipt.shop_id = {shopId} AND receipt.supplier_id = {supplierId} AND receipt.id = ANY({selected})
            )
            ORDER BY bill.id FOR NO KEY UPDATE
            """).ToListAsync(ct);
        _ = await context
            .Set<Intelibill.Domain.Entities.PurchaseReceiptValue>()
            .Where(row => row.ShopId == shopId
            && row.SupplierId == supplierId
            && selected
            .Contains(row.Id))
            .OrderBy(row => row.Id)
            .ForNoKeyUpdate()
            .Select(row => row.Id)
            .ToListAsync(ct);
        return RowLockOutcome.Acquired;
    }

    private async Task<RowLockOutcome> WithTimeoutAsync(Func<Task<RowLockOutcome>> action, CancellationToken ct)
    {
        if (!context.Database.IsNpgsql())
        {
            return RowLockOutcome.Acquired;
        }

        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Supplier return locks require a transaction.");
        }

        var prior = await context.ReadLockTimeoutAsync(ct);
        await context.SetLockTimeoutAsync(LockWait.Standard, ct);
        try
        {
            var result = await action();
            await context.SetLocalConfigAsync("lock_timeout", prior, ct);
            return result;
        }
        catch (Exception ex) when ((ex as PostgresException ?? ex.InnerException as PostgresException)?.SqlState == PostgresErrorCodes
            .LockNotAvailable)
        {
            return RowLockOutcome.TimedOut;
        }
    }
}

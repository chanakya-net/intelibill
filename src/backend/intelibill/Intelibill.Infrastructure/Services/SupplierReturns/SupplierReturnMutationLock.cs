using Intelibill.Application.Features.SupplierReturns.Services;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Infrastructure.Services.SupplierReturns;

internal sealed class SupplierReturnMutationLock(ApplicationDbContext context) : ISupplierReturnMutationLock
{
    public Task<RowLockOutcome> LockAsync(Guid shopId, Guid supplierId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        WithTimeoutAsync(() => LockSourceAsync(shopId, supplierId, ids, cancellationToken), cancellationToken);

    public Task<RowLockOutcome> LockReturnAsync(Guid shopId, Guid id, CancellationToken cancellationToken) =>
        WithTimeoutAsync(async () =>
        {
            var rows = await context.Database.SqlQuery<Guid>($"""
                SELECT id AS "Value" FROM supplier_returns WHERE id = {id} AND shop_id = {shopId} FOR NO KEY UPDATE
                """).ToListAsync(cancellationToken);
            return rows.Count == 0 ? RowLockOutcome.NotFound : RowLockOutcome.Acquired;
        }, cancellationToken);

    private async Task<RowLockOutcome> LockSourceAsync(Guid shopId, Guid supplierId, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var supplier = await context.Database.SqlQuery<Guid>($"""
            SELECT id AS "Value" FROM suppliers WHERE id = {supplierId} AND shop_id = {shopId} FOR NO KEY UPDATE
            """).ToListAsync(ct);
        if (supplier.Count == 0)
            return RowLockOutcome.NotFound;
        if (ids.Count == 0)
            return RowLockOutcome.Acquired;

        var selected = ids.ToArray();
        // Resolve the receipt's current original after taking the supplier lock. Bill posting and void use the same order.
        _ = await context.Database.SqlQuery<Guid>($"""
            SELECT bill.id AS "Value" FROM supplier_bills bill
            WHERE bill.shop_id = {shopId} AND bill.supplier_id = {supplierId} AND bill.id IN (
                SELECT receipt.supplier_bill_id FROM purchase_receipt_values receipt
                WHERE receipt.shop_id = {shopId} AND receipt.supplier_id = {supplierId} AND receipt.id = ANY({selected})
            )
            ORDER BY bill.id FOR NO KEY UPDATE
            """).ToListAsync(ct);
        _ = await context.Database.SqlQuery<Guid>($"""
            SELECT id AS "Value" FROM purchase_receipt_values
            WHERE shop_id = {shopId} AND supplier_id = {supplierId} AND id = ANY({selected})
            ORDER BY id FOR NO KEY UPDATE
            """).ToListAsync(ct);
        return RowLockOutcome.Acquired;
    }

    private async Task<RowLockOutcome> WithTimeoutAsync(Func<Task<RowLockOutcome>> action, CancellationToken ct)
    {
        if (!context.Database.IsNpgsql())
            return RowLockOutcome.Acquired;
        if (context.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Supplier return locks require a transaction.");

        var prior = await context.Database.SqlQuery<string>($"SELECT current_setting('lock_timeout') AS \"Value\"").SingleAsync(ct);
        await context.SetLockTimeoutAsync(LockWait.Standard, ct);
        try
        {
            var result = await action();
            await context.Database.ExecuteSqlAsync($"SELECT set_config('lock_timeout', {prior}, true)", ct);
            return result;
        }
        catch (Exception ex) when (
            (ex as PostgresException ?? ex.InnerException as PostgresException)?.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            return RowLockOutcome.TimedOut;
        }
    }
}

using Intelibill.Shared.Web.Persistence;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Infrastructure.Repositories;

internal sealed class PaymentReceiptRepository(ApplicationDbContext context)
    : RepositoryBase<PaymentReceipt>(context), IPaymentReceiptRepository
{

    public async Task<PaymentReceipt?> GetByShopAndIdAsync(Guid shopId, Guid receiptId, CancellationToken cancellationToken = default) =>
        await DbSet.FirstOrDefaultAsync(r => r.Id == receiptId && r.ShopId == shopId, cancellationToken);

    public async Task<IReadOnlyList<PaymentReceipt>> GetByPartyAsync(
        Guid shopId,
        PaymentPartyType partyType,
        Guid partyId,
        CancellationToken cancellationToken = default) =>
        await DbSet
            .AsNoTracking()
            .Where(r => r.ShopId == shopId && r.PartyType == partyType && r.PartyId == partyId)
            .OrderByDescending(r => r.BusinessDate)
            .ThenByDescending(r => r.ReceivedAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PaymentAllocation>> GetAllocationsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> receiptIds,
        CancellationToken cancellationToken = default)
    {
        if (receiptIds.Count == 0)
            return [];

        return await Context.PaymentAllocations
            .AsNoTracking()
            .Where(a => a.ShopId == shopId && receiptIds.Contains(a.ReceiptId))
            .OrderBy(a => a.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PaymentReversal>> GetReversalsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> receiptIds,
        CancellationToken cancellationToken = default)
    {
        if (receiptIds.Count == 0)
            return [];

        return await Context.PaymentReversals
            .AsNoTracking()
            .Where(r => r.ShopId == shopId && receiptIds.Contains(r.ReceiptId))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, decimal>> GetActiveAllocatedByTargetAsync(
        Guid shopId,
        PaymentAllocationTargetType targetType,
        IReadOnlyCollection<Guid> targetIds,
        CancellationToken cancellationToken = default)
    {
        if (targetIds.Count == 0)
            return new Dictionary<Guid, decimal>();

        var rows = await ActiveAllocations(shopId, targetType)
            .Where(a => targetIds.Contains(a.TargetId))
            .GroupBy(a => a.TargetId)
            .Select(g => new { TargetId = g.Key, Amount = g.Sum(a => a.Amount) })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(r => r.TargetId, r => r.Amount);
    }

    public async Task<bool> HasActiveAllocationsAsync(
        Guid shopId,
        PaymentAllocationTargetType targetType,
        Guid targetId,
        CancellationToken cancellationToken = default) =>
        await ActiveAllocations(shopId, targetType).AnyAsync(a => a.TargetId == targetId, cancellationToken);

    public async Task AddAllocationAsync(PaymentAllocation allocation, CancellationToken cancellationToken = default) =>
        await Context.PaymentAllocations.AddAsync(allocation, cancellationToken);

    public async Task AddReversalAsync(PaymentReversal reversal, CancellationToken cancellationToken = default) =>
        await Context.PaymentReversals.AddAsync(reversal, cancellationToken);

    public async Task<RowLockOutcome> LockPartyAndTargetsAsync(
        Guid shopId,
        PaymentPartyType partyType,
        Guid partyId,
        IReadOnlyCollection<Guid> targetIds,
        IReadOnlyCollection<Guid> supplierBillIds,
        CancellationToken cancellationToken = default)
    {
        if (!Context.Database.IsNpgsql())
            return RowLockOutcome.Acquired;

        if (Context.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Payment locks must be taken inside a transaction.");

        await Context.Database.ExecuteSqlAsync(
            $"SELECT set_config('lock_timeout', {DatabaseLockTimeouts.Value(Context, LockWait.Standard)}, true)",
            cancellationToken);

        var ordered = targetIds.Distinct().Order().ToArray();
        try
        {
            // Same order as a sale return: the party first, then its documents sorted by id. NO KEY
            // UPDATE, so inserts that only reference these rows do not queue behind the lock.
            var party = partyType == PaymentPartyType.Customer
                ? await Context.Database
                    .SqlQuery<Guid>($"SELECT id AS \"Value\" FROM customers WHERE id = {partyId} AND shop_id = {shopId} FOR NO KEY UPDATE")
                    .ToListAsync(cancellationToken)
                : await Context.Database
                    .SqlQuery<Guid>($"SELECT id AS \"Value\" FROM suppliers WHERE id = {partyId} AND shop_id = {shopId} FOR NO KEY UPDATE")
                    .ToListAsync(cancellationToken);
            if (party.Count == 0)
                return RowLockOutcome.NotFound;

            if (partyType == PaymentPartyType.Supplier && supplierBillIds.Count > 0)
            {
                foreach (var billId in supplierBillIds.Distinct().Order())
                {
                    await Context.Database.ExecuteSqlAsync(
                        $"""
                        UPDATE supplier_bills SET booking_date = booking_date
                        WHERE id = {billId} AND shop_id = {shopId} AND supplier_id = {partyId}
                        """,
                        cancellationToken);
                }
            }

            foreach (var targetId in ordered)
            {
                // A missing target is not an error here: the planner reports it with its own code.
                if (partyType == PaymentPartyType.Customer)
                {
                    _ = await Context.Database
                        .SqlQuery<Guid>($"SELECT id AS \"Value\" FROM sales WHERE id = {targetId} AND shop_id = {shopId} FOR NO KEY UPDATE")
                        .ToListAsync(cancellationToken);
                }
                else
                {
                    // A no-op UPDATE, not SELECT … FOR NO KEY UPDATE: it takes the same row lock and also
                    // moves the row's xmin. Void, supplier reassignment and cost correction write this row
                    // xmin-checked after checking it has no allocations, so one that read before this
                    // commits fails its save as a concurrent change instead of stranding the allocation.
                    _ = await Context.Database.ExecuteSqlAsync(
                        $"UPDATE purchase_receipt_values SET received_quantity = received_quantity WHERE id = {targetId} AND shop_id = {shopId}",
                        cancellationToken);
                }
            }
        }
        // Npgsql counts a lock timeout as transient, so the execution strategy hands it back wrapped.
        catch (Exception ex) when ((ex as PostgresException ?? ex.InnerException as PostgresException)?.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            return RowLockOutcome.TimedOut;
        }

        return RowLockOutcome.Acquired;
    }

    private IQueryable<PaymentAllocation> ActiveAllocations(Guid shopId, PaymentAllocationTargetType targetType) =>
        Context.PaymentAllocations
            .AsNoTracking()
            .Where(a => a.ShopId == shopId
                && a.TargetType == targetType
                && !Context.PaymentReversals.Any(r => r.ReceiptId == a.ReceiptId));
}

using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed class SupplierBillRepository(ApplicationDbContext db, IPaymentReceiptRepository payments)
    : RepositoryBase<SupplierBill>(db), ISupplierBillRepository
{
    public Task<SupplierBill?> GetDetailAsync(Guid shopId, Guid billId, CancellationToken ct) =>
        DbSet.AsNoTracking().Include(bill => bill.Lines).SingleOrDefaultAsync(bill => bill.ShopId == shopId && bill.Id == billId, ct);

    public async Task<IReadOnlyList<SupplierBill>> GetDetailsAsync(Guid shopId, IReadOnlyCollection<Guid> billIds, CancellationToken ct) =>
        billIds.Count == 0 ? [] : await DbSet.AsNoTracking().Include(bill => bill.Lines)
            .Where(bill => bill.ShopId == shopId && billIds.Contains(bill.Id))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<SupplierBill>> GetReturnCreditNotesAsync(Guid shopId, Guid returnId, CancellationToken ct) =>
        await DbSet.AsNoTracking().Where(bill => bill.ShopId == shopId && bill.SupplierReturnId == returnId)
            .OrderBy(bill => bill.SupplierDocumentNumber).ToListAsync(ct);

    public Task<SupplierBill?> GetForVoidAsync(Guid shopId, Guid billId, CancellationToken ct) =>
        DbSet.SingleOrDefaultAsync(bill => bill.ShopId == shopId && bill.Id == billId, ct);

    public Task<SupplierBillVoidSource?> GetVoidSourceAsync(Guid shopId, Guid billId, CancellationToken ct) =>
        DbSet.Where(bill => bill.ShopId == shopId && bill.Id == billId)
            .Select(bill => new SupplierBillVoidSource(bill.SupplierId, bill.RecipientGstin))
            .SingleOrDefaultAsync(ct);

    public Task<string[]> GetRecipientGstinsAsync(Guid shopId, Guid[] billIds, CancellationToken ct) =>
        DbSet.Where(bill => bill.ShopId == shopId && billIds.Contains(bill.Id) && bill.RecipientGstin != null)
            .Select(bill => bill.RecipientGstin!)
            .Distinct()
            .ToArrayAsync(ct);

    public Task<bool> ExistsDocumentAsync(
        Guid shopId,
        Guid supplierId,
        DateOnly fiscalYearStart,
        SupplierBillDocumentType type,
        string documentIdentity,
        CancellationToken ct) =>
        DbSet.AnyAsync(bill => bill.ShopId == shopId
            && bill.SupplierId == supplierId
            && bill.FiscalYearStart == fiscalYearStart
            && bill.DocumentType == type
            && bill.SupplierDocumentIdentity == documentIdentity
            && bill.Status == SupplierBillStatus.Recorded, ct);

    public Task<bool> HasActiveAllocationsAsync(Guid shopId, Guid billId, CancellationToken ct) =>
        payments.HasActiveAllocationsAsync(shopId, PaymentAllocationTargetType.SupplierBill, billId, ct);

    public Task<bool> HasRecordedNotesAsync(Guid shopId, Guid billId, CancellationToken ct) =>
        DbSet.AnyAsync(bill => bill.ShopId == shopId && bill.OriginalBillId == billId && bill.Status == SupplierBillStatus.Recorded, ct);

    public async Task<IReadOnlyList<SupplierBill>> GetPageAsync(Guid shopId, SupplierBillListFilter filter, CancellationToken ct)
    {
        var query = DbSet.AsNoTracking().Where(bill => bill.ShopId == shopId);
        if (filter.SupplierId is { } supplier)
        {
            query = query.Where(bill => bill.SupplierId == supplier);
        }

        if (filter.Status is { } status)
        {
            query = query.Where(bill => bill.Status == status);
        }

        if (filter.FromDate is { } from)
        {
            query = query.Where(bill => bill.BookingDate >= from);
        }

        if (filter.ToDate is { } to)
        {
            query = query.Where(bill => bill.BookingDate <= to);
        }

        if (filter.DocumentType is { } type)
        {
            query = query.Where(bill => bill.DocumentType == type);
        }

        if (filter is { AfterDate: { } date, AfterId: { } id })
        {
            query = query.Where(bill => bill.BookingDate < date || (bill.BookingDate == date && bill.Id.CompareTo(id) < 0));
        }

        return await query.OrderByDescending(bill => bill.BookingDate)
            .ThenByDescending(bill => bill.Id)
            .Take(filter.Limit)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SupplierBillReceiptLot>> GetReceiptLotsAsync(
        Guid shopId, IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        await (
            from receipt in Context.PurchaseReceiptValues
            join batch in Context.InventoryBatches on receipt.InventoryBatchId equals batch.Id
            where receipt.ShopId == shopId && ids.Contains(receipt.Id)
            select new SupplierBillReceiptLot(
                receipt,
                batch.IsVoided || Context.PurchaseReceiptReversals.Any(reversal => reversal.ReceiptValueId == receipt.Id)))
            .ToListAsync(ct);

    public Task<Guid[]> GetLinkedLotIdsAsync(Guid shopId, Guid billId, CancellationToken ct) =>
        Context.PurchaseReceiptValues.Where(receipt => receipt.ShopId == shopId && receipt.SupplierBillId == billId)
            .Select(receipt => receipt.Id)
            .ToArrayAsync(ct);

    public async Task<IReadOnlyList<PurchaseReceiptValue>> GetLinkedLotsAsync(Guid shopId, Guid billId, CancellationToken ct) =>
        await Context.PurchaseReceiptValues.Where(receipt => receipt.ShopId == shopId && receipt.SupplierBillId == billId)
            .OrderBy(receipt => receipt.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<UnbilledReceiptLot>> GetUnbilledLotsAsync(
        Guid shopId, Guid supplierId, UnbilledLotFilter filter, CancellationToken ct)
    {
        DateTimeOffset? after = null;
        if (filter.Cursor is { } cursor)
        {
            after = await Context.PurchaseReceiptValues.Where(r => r.ShopId == shopId && r.SupplierId == supplierId && r.Id == cursor)
                .Select(r => (DateTimeOffset?)r.ReceivedAt).SingleOrDefaultAsync(ct);
            if (after is null)
            {
                return [];
            }
        }

        var cursorId = filter.Cursor.GetValueOrDefault();
        return await (
            from receipt in Context.PurchaseReceiptValues.AsNoTracking()
            join batch in Context.InventoryBatches on receipt.InventoryBatchId equals batch.Id
            join item in Context.Items on receipt.ItemId equals item.Id
            join line in Context.PurchaseOrderReceiptLines on receipt.PurchaseOrderReceiptLineId equals (Guid?)line.Id into lines
            from line in lines.DefaultIfEmpty()
            join orderReceipt in Context.PurchaseOrderReceipts on line.PurchaseOrderReceiptId equals orderReceipt.Id into groups
            from orderReceipt in groups.DefaultIfEmpty()
            where receipt.ShopId == shopId && receipt.SupplierId == supplierId && receipt.SupplierBillId == null && !batch.IsVoided
                && !Context.PurchaseReceiptReversals.Any(reversal => reversal.ReceiptValueId == receipt.Id)
                && (filter.PurchaseOrderId == null || orderReceipt.PurchaseOrderId == filter.PurchaseOrderId)
                && (filter.PurchaseOrderReceiptId == null || orderReceipt.Id == filter.PurchaseOrderReceiptId)
                && (filter.ReceiptIds.Length == 0 || filter.ReceiptIds.Contains(receipt.Id))
                && (after == null || receipt.ReceivedAt < after || (receipt.ReceivedAt == after && receipt.Id.CompareTo(cursorId) < 0))
            orderby receipt.ReceivedAt descending, receipt.Id descending
            select new UnbilledReceiptLot(
                receipt.Id,
                batch.Id,
                batch.BatchNumber,
                item.Id,
                item.Name,
                item.HsnCode,
                item.UnitCode,
                item.QuantityScale,
                receipt.ReceivedQuantity,
                receipt.EffectiveTotalCost,
                receipt.ReceivedAt,
                (Guid?)orderReceipt.PurchaseOrderId,
                (Guid?)orderReceipt.Id)).Take(filter.Limit).ToListAsync(ct);
    }
}

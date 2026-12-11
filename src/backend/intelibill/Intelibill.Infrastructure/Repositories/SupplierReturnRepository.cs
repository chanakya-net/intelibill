using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed class SupplierReturnRepository(ApplicationDbContext context)
    : RepositoryBase<SupplierReturn>(context), ISupplierReturnRepository
{
    private IQueryable<SupplierReturn> ShopReturns(Guid shopId) =>
        Context.SupplierReturns.AsNoTracking().Where(row => row.ShopId == shopId);

    private IQueryable<SupplierReturn> Details(Guid shopId) => IncludeDetails(ShopReturns(shopId));

    private static IQueryable<SupplierReturn> IncludeDetails(IQueryable<SupplierReturn> rows) => rows
        .Include(row => row.Lines)
        .Include(row => row.Credit)
        .ThenInclude(credit => credit!.Lines);
    public Task<SupplierReturn?> GetDetailAsync(Guid shopId, Guid id, CancellationToken cancellationToken) => Details(shopId)
        .AsNoTracking()
        .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    public async Task<IReadOnlyList<SupplierReturn>> GetByReceiptsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken) => await Details(shopId)
        .Where(x => x.Lines.Any(l => ids.Contains(l.ReceiptValueId)))
        .ToListAsync(cancellationToken);
    public async Task<IReadOnlyDictionary<Guid, decimal>> GetShippedQuantitiesAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> receiptIds,
        CancellationToken cancellationToken)
    {
        if (receiptIds.Count == 0)
        {
            return new Dictionary<Guid, decimal>();
        }

        return await Context.SupplierReturnLines.AsNoTracking()
            .Where(line => line.ShopId == shopId && receiptIds.Contains(line.ReceiptValueId))
            .GroupBy(line => line.ReceiptValueId)
            .Select(group => new { ReceiptId = group.Key, Quantity = group.Sum(line => line.Quantity) })
            .ToDictionaryAsync(row => row.ReceiptId, row => row.Quantity, cancellationToken);
    }

    public async Task<IReadOnlyList<SupplierReturn>> ListAsync(
        Guid shopId,
        SupplierReturnHistoryFilter filter,
        int page,
        int pageSize,
        CancellationToken cancellationToken) => await IncludeDetails(MatchingReturns(shopId, filter))
        .OrderByDescending(row => row.ShippedAt)
        .ThenByDescending(row => row.Id)
        .Skip(checked((page - 1) * pageSize))
        .Take(pageSize)
        .ToListAsync(cancellationToken);

    public Task<int> CountAsync(Guid shopId, SupplierReturnHistoryFilter filter, CancellationToken cancellationToken) =>
        MatchingReturns(shopId, filter).CountAsync(cancellationToken);

    private IQueryable<SupplierReturn> MatchingReturns(Guid shopId, SupplierReturnHistoryFilter filter)
    {
        var rows = ShopReturns(shopId);
        if (filter.SupplierId is { } supplierId)
        {
            rows = rows.Where(row => row.SupplierId == supplierId);
        }

        if (filter.ReceiptId is { } receiptId)
        {
            rows = rows.Where(row => row.Lines.Any(line => line.ReceiptValueId == receiptId));
        }

        if (filter.Status is { } status)
        {
            rows = rows.Where(row => row.Status == status);
        }

        if (filter.Search is not { Length: > 0 } search)
        {
            return rows;
        }

        var pattern = PartyDirectorySearch.Pattern(search);
        return rows.Where(row =>
            EF.Functions.ILike(row.ReturnNumber, pattern, "\\")
            || EF.Functions.ILike(row.SupplierName, pattern, "\\")
            || EF.Functions.ILike(row.Reason, pattern, "\\")
            || (row.Credit != null && EF.Functions.ILike(row.Credit.SupplierReference ?? "", pattern, "\\"))
            || row.Lines.Any(line => EF.Functions.ILike(line.ItemName, pattern, "\\")));
    }

    public async Task AddCreditAsync(
        SupplierReturnCredit credit,
        CancellationToken cancellationToken) => await Context.SupplierReturnCredits.AddAsync(credit, cancellationToken);
    public async Task<IReadOnlyList<PurchaseReceiptValue>> GetReceiptsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        // Query after root locks; reload any entity the command may have resolved before locking.
        var rows = await Context.PurchaseReceiptValues.Where(x => x.ShopId == shopId && ids.Contains(x.Id)).ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            await Context.Entry(row).ReloadAsync(cancellationToken);
        }

        return rows;
    }
    public async Task<IReadOnlyList<PurchaseReceiptValue>> GetGroupReceiptsAsync(
        Guid shopId,
        Guid groupId,
        CancellationToken cancellationToken)
    {
        var lineIds = await Context.PurchaseOrderReceiptLines.AsNoTracking()
            .Where(line => line.PurchaseOrderReceiptId == groupId
                && Context.PurchaseOrderReceipts.Any(receipt => receipt.Id == groupId && receipt.ShopId == shopId))
            .Select(line => line.Id).ToListAsync(cancellationToken);
        return await Context.PurchaseReceiptValues.AsNoTracking()
            .Where(receipt => receipt.ShopId == shopId
                && receipt.PurchaseOrderReceiptLineId.HasValue
                && lineIds.Contains(receipt.PurchaseOrderReceiptLineId.Value))
            .ToListAsync(cancellationToken);
    }
    public async Task<IReadOnlyList<PurchaseReceiptValue>> GetByPoLineIdsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken) => await Context.PurchaseReceiptValues
        .AsNoTracking()
        .Where(x => x.ShopId == shopId && x.PurchaseOrderReceiptLineId.HasValue && ids.Contains(x.PurchaseOrderReceiptLineId.Value))
        .ToListAsync(cancellationToken);
    public async Task<IReadOnlyList<SupplierReturn>> GetByLedgerEntriesAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken) => await Details(shopId)
        .Where(
            x => x.Credit != null
                && x.Credit.Lines.Any(l => l.SupplierLedgerEntryId.HasValue && ids.Contains(l.SupplierLedgerEntryId.Value)))
        .ToListAsync(cancellationToken);
    public Task<bool> HasCountHistoryAsync(
        Guid shopId,
        Guid batchId,
        CancellationToken cancellationToken) => Context.StockCounts
        .AnyAsync(x => x.ShopId == shopId && x.InventoryBatchId == batchId, cancellationToken);
}
internal sealed class PurchaseReceiptReversalRepository(ApplicationDbContext context)
    : RepositoryBase<PurchaseReceiptReversal>(context), IPurchaseReceiptReversalRepository
{
    public async Task<IReadOnlyList<PurchaseReceiptReversal>> GetByReceiptsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken) => await Context.PurchaseReceiptReversals
        .AsNoTracking()
        .Where(x => x.ShopId == shopId && ids.Contains(x.ReceiptValueId))
        .ToListAsync(cancellationToken);
}

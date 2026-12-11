using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Interfaces.Repositories;

public interface ISupplierBillRepository : IRepository<SupplierBill>
{
    Task<SupplierBill?> GetDetailAsync(Guid shopId, Guid billId, CancellationToken ct);

    Task<IReadOnlyList<SupplierBill>> GetDetailsAsync(Guid shopId, IReadOnlyCollection<Guid> billIds, CancellationToken ct);

    Task<IReadOnlyList<SupplierBill>> GetReturnCreditNotesAsync(Guid shopId, Guid returnId, CancellationToken ct);

    Task<SupplierBill?> GetForVoidAsync(Guid shopId, Guid billId, CancellationToken ct);

    Task<SupplierBillVoidSource?> GetVoidSourceAsync(Guid shopId, Guid billId, CancellationToken ct);

    Task<string[]> GetRecipientGstinsAsync(Guid shopId, Guid[] billIds, CancellationToken ct);

    Task<bool> ExistsDocumentAsync(
        Guid shopId,
        Guid supplierId,
        DateOnly fiscalYearStart,
        SupplierBillDocumentType type,
        string documentIdentity,
        CancellationToken ct);

    Task<bool> HasActiveAllocationsAsync(Guid shopId, Guid billId, CancellationToken ct);

    Task<bool> HasRecordedNotesAsync(Guid shopId, Guid billId, CancellationToken ct);

    Task<IReadOnlyList<SupplierBill>> GetPageAsync(Guid shopId, SupplierBillListFilter filter, CancellationToken ct);

    Task<IReadOnlyList<SupplierBillReceiptLot>> GetReceiptLotsAsync(Guid shopId, IReadOnlyCollection<Guid> ids, CancellationToken ct);

    Task<Guid[]> GetLinkedLotIdsAsync(Guid shopId, Guid billId, CancellationToken ct);

    Task<IReadOnlyList<PurchaseReceiptValue>> GetLinkedLotsAsync(Guid shopId, Guid billId, CancellationToken ct);

    Task<IReadOnlyList<UnbilledReceiptLot>> GetUnbilledLotsAsync(
        Guid shopId, Guid supplierId, UnbilledLotFilter filter, CancellationToken ct);
}

public sealed record UnbilledLotFilter(Guid? PurchaseOrderId, Guid? PurchaseOrderReceiptId, Guid[] ReceiptIds, Guid? Cursor, int Limit);

public sealed record SupplierBillListFilter(
    Guid? SupplierId,
    SupplierBillStatus? Status,
    DateOnly? FromDate,
    DateOnly? ToDate,
    SupplierBillDocumentType? DocumentType,
    DateOnly? AfterDate,
    Guid? AfterId,
    int Limit);

public sealed record SupplierBillReceiptLot(PurchaseReceiptValue Receipt, bool Unavailable);

public sealed record UnbilledReceiptLot(
    Guid ReceiptValueId,
    Guid InventoryBatchId,
    string BatchNumber,
    Guid ItemId,
    string Description,
    string? HsnSac,
    string? UnitCode,
    int QuantityScale,
    decimal Quantity,
    decimal TotalCost,
    DateTimeOffset ReceivedAt,
    Guid? PurchaseOrderId,
    Guid? PurchaseOrderReceiptId);

public sealed record SupplierBillVoidSource(Guid SupplierId, string? RecipientGstin);

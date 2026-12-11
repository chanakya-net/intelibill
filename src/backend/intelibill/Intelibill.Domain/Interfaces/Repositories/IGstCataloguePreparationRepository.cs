using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Interfaces.Repositories;

public sealed record GstCatalogueScanStatusCounts(
    int Total,
    int Scanned,
    int Ready,
    int NeedsReview,
    int Applied,
    int Failed);

public sealed record SupplierBillItemTaxEvidence(
    Guid ItemId,
    string? HsnCode,
    decimal TaxRatePercent,
    DateOnly InvoiceDate);

public interface IGstCataloguePreparationRepository
{
    Task<GstCatalogueScan?> FindActiveScanByFingerprintAsync(
        Guid shopId,
        string targetFingerprint,
        CancellationToken ct = default);

    Task<GstCatalogueScan?> GetLatestScanAsync(Guid shopId, CancellationToken ct = default);

    Task<GstCatalogueScan?> GetScanByIdAsync(Guid shopId, Guid scanId, CancellationToken ct = default);

    Task AddScanAsync(GstCatalogueScan scan, CancellationToken ct = default);

#pragma warning disable IB1004 // Preserve interface and implementation signatures.
    Task<(IReadOnlyList<GstCatalogueScanRow> Rows, int TotalCount)> GetRowsPageAsync(
        Guid shopId,
        Guid scanId,
        GstCatalogueScanRowStatus? status,
        string? search,
        int page,
        int pageSize,
        CancellationToken ct = default);
#pragma warning restore IB1004

    Task<IReadOnlyList<GstCatalogueScanRow>> GetRowsByIdsAsync(
        Guid shopId,
        Guid scanId,
        IReadOnlyCollection<Guid> rowIds,
        CancellationToken ct = default);

    Task<IReadOnlyList<GstCatalogueScanRow>> GetRowsByStatusAsync(
        Guid shopId,
        Guid scanId,
        GstCatalogueScanRowStatus status,
        CancellationToken ct = default);

    Task<IReadOnlyList<GstCatalogueScanRow>> GetRowsByGroupKeyAsync(
        Guid shopId,
        Guid scanId,
        string groupKey,
        CancellationToken ct = default);

    Task<IReadOnlyList<GstCatalogueScanRow>> GetPendingRowsAsync(
        Guid shopId,
        Guid scanId,
        int take,
        CancellationToken ct = default);

    Task<IReadOnlyList<GstCatalogueScanRow>> GetRetryableRowsAsync(
        Guid shopId,
        Guid scanId,
        bool includeNeedsReview,
        CancellationToken ct = default);

    Task AddRowsAsync(IEnumerable<GstCatalogueScanRow> rows, CancellationToken ct = default);

    Task<GstCatalogueScanStatusCounts> CountStatusesAsync(Guid shopId, Guid scanId, CancellationToken ct = default);

    Task<IReadOnlyList<Item>> GetActiveItemsPageAsync(
        Guid shopId,
        Guid? afterItemId,
        int pageSize,
        CancellationToken ct = default);

    Task<IReadOnlyList<Service>> GetActiveServicesPageAsync(
        Guid shopId,
        Guid? afterServiceId,
        int pageSize,
        CancellationToken ct = default);

    Task<IReadOnlyList<InventoryBatch>> GetNonVoidedBatchesForItemsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> itemIds,
        CancellationToken ct = default);

    Task<IReadOnlyList<SupplierBillItemTaxEvidence>> GetSupplierTaxEvidenceForItemsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> itemIds,
        CancellationToken ct = default);

    Task<GstCatalogueBulkApply?> FindBulkApplyByOperationKeyAsync(
        Guid shopId,
        string operationKey,
        CancellationToken ct = default);

    Task<GstCatalogueBulkApply?> GetBulkApplyByIdAsync(
        Guid shopId,
        Guid bulkApplyId,
        CancellationToken ct = default);

    Task AddBulkApplyAsync(GstCatalogueBulkApply bulkApply, CancellationToken ct = default);
}

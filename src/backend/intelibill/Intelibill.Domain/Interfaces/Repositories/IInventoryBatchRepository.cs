using Intelibill.Domain.Entities;

namespace Intelibill.Domain.Interfaces.Repositories;

public interface IInventoryBatchRepository : IRepository<InventoryBatch>
{
    Task<IReadOnlyList<InventoryBatch>> GetForCostUpdateAsync(Guid shopId, IReadOnlyCollection<Guid> ids, CancellationToken ct);

    Task<IReadOnlyList<InventoryBatch>> GetByItemAsync(Guid shopId, Guid itemId, CancellationToken cancellationToken = default);
    Task<InventoryBatch?> GetByBatchNumberAsync(
        Guid shopId,
        Guid itemId,
        string batchNumber,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InventoryBatch>> GetByShopAsync(Guid shopId, CancellationToken cancellationToken = default);
    Task<InventoryBatchPage> GetPageAsync(InventoryBatchPageFilter filter, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ExpiringBatchAlertReadModel>> GetExpiringBatchAlertsAsync(
        Guid shopId,
        DateOnly today,
        CancellationToken cancellationToken = default);
    IAsyncEnumerable<InventoryBatch> StreamActiveSellableWithItemByShopAsync(Guid shopId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InventoryBatch>> GetByItemIdsAndBatchNumbersAsync(
        Guid shopId,
        IReadOnlyList<Guid> itemIds,
        IReadOnlyList<string> batchNumbers,
        CancellationToken cancellationToken = default);
    Task<InventoryBatch?> GetByIdWithItemAsync(Guid batchId, Guid shopId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InventoryBatch>> GetAvailableByBarcodeAsync(
        Guid shopId,
        string barcode,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InventoryBatch>> SearchAvailableByProductNameOrBatchNumberAsync(
        Guid shopId,
        string searchTerm,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InventoryBatch>> SearchAvailableByNameBatchNumberOrBarcodeAsync(
        Guid shopId,
        string searchTerm,
        CancellationToken cancellationToken = default);
    Task<QuarantineStockValuation> GetQuarantineStockValuationAsync(Guid shopId, CancellationToken cancellationToken = default);
    Task<decimal> GetStockValueAtCostByShopAsync(Guid shopId, CancellationToken cancellationToken = default);
}

public readonly record struct QuarantineStockValuation(decimal Quantity, decimal RecordedValue);

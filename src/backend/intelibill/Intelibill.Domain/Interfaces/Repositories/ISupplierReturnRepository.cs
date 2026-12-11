using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Interfaces.Repositories;

public sealed record SupplierReturnHistoryFilter(
    Guid? SupplierId,
    Guid? ReceiptId,
    SupplierReturnStatus? Status,
    string? Search);

public interface ISupplierReturnRepository : IRepository<SupplierReturn>
{
    Task<SupplierReturn?> GetDetailAsync(Guid shopId, Guid returnId, CancellationToken cancellationToken);
    Task<IReadOnlyList<SupplierReturn>> GetByReceiptsAsync(Guid shopId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>The quantity shipped back to the supplier from each receipt lot; lots with none are absent.</summary>
    Task<IReadOnlyDictionary<Guid, decimal>> GetShippedQuantitiesAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> receiptIds,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<SupplierReturn>> ListAsync(
        Guid shopId,
        SupplierReturnHistoryFilter filter,
        int page,
        int pageSize,
        CancellationToken cancellationToken);
    Task<int> CountAsync(Guid shopId, SupplierReturnHistoryFilter filter, CancellationToken cancellationToken);
    Task AddCreditAsync(SupplierReturnCredit credit, CancellationToken cancellationToken);
    Task<IReadOnlyList<PurchaseReceiptValue>> GetReceiptsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<PurchaseReceiptValue>> GetGroupReceiptsAsync(Guid shopId, Guid groupId, CancellationToken cancellationToken);
    Task<IReadOnlyList<PurchaseReceiptValue>> GetByPoLineIdsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<SupplierReturn>> GetByLedgerEntriesAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken);
    Task<bool> HasCountHistoryAsync(Guid shopId, Guid batchId, CancellationToken cancellationToken);
}

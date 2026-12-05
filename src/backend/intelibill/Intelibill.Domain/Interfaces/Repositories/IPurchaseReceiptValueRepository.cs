using Intelibill.Domain.Entities;

namespace Intelibill.Domain.Interfaces.Repositories;

public interface IPurchaseReceiptValueRepository : IRepository<PurchaseReceiptValue>
{
    Task<PurchaseReceiptValue?> GetByBatchAsync(Guid shopId, Guid inventoryBatchId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseReceiptValue>> GetByBatchIdsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> batchIds,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseReceiptValue>> GetByShopAsync(Guid shopId, CancellationToken cancellationToken = default);
}

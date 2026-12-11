using Intelibill.Domain.Entities;
namespace Intelibill.Domain.Interfaces.Repositories;

public interface IBatchDispositionRepository
{
    /// <summary>Locks the batch's item total row, then the batch row, for the rest of the transaction.</summary>
    Task<InventoryBatch?> LockBatchAsync(Guid shopId, Guid batchId, CancellationToken ct);

    /// <summary>Locks every item total row of the batches, then every batch row, each in key order.</summary>
    Task LockBatchesAsync(Guid shopId, IReadOnlyCollection<Guid> batchIds, CancellationToken ct);
    Task<BatchDispositionChange?> GetRootAsync(Guid shopId, Guid batchId, Guid rootId, CancellationToken ct);
    Task<decimal> GetRemainingAsync(Guid shopId, Guid rootId, CancellationToken ct);

    /// <summary>The batch's open holds: its roots less their children, including changes staged but not yet saved.</summary>
    Task<decimal> GetHeldAsync(Guid shopId, Guid batchId, CancellationToken ct);
    Task<bool> HasDateCorrectionAsync(Guid shopId, Guid batchId, DateOnly expiryDate, DateTimeOffset after, CancellationToken ct);
    Task<bool> HasHistoryAsync(Guid shopId, Guid batchId, CancellationToken ct);
    Task<IReadOnlyList<BatchDispositionChange>> GetHistoryAsync(Guid shopId, Guid batchId, CancellationToken ct);
    Task AddAsync(BatchDispositionChange change, CancellationToken ct);
}

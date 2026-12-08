using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record PurchaseReceiptCostCorrectedDomainEvent(
    Guid ShopId,
    Guid CostAdjustmentId,
    Guid ReceiptValueId,
    Guid InventoryBatchId,
    decimal PriorTotalCost,
    decimal RevisedTotalCost,
    decimal Delta,
    string Reason) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

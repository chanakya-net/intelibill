using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record StockCountRecordedDomainEvent(
    Guid ShopId,
    Guid StockCountId,
    Guid ItemId,
    Guid InventoryBatchId,
    decimal ObservedQuantity,
    decimal CountedQuantity,
    decimal Delta,
    Guid? InventoryAdjustmentId,
    string Reason) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

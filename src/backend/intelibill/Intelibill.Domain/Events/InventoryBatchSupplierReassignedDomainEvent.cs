using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record InventoryBatchSupplierReassignedDomainEvent(
    Guid ShopId,
    Guid ItemId,
    Guid BatchId,
    string BatchNumber,
    Guid? PreviousSupplierId,
    Guid NewSupplierId) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

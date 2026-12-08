using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record InventoryBatchVoidedAuditDomainEvent(
    Guid ShopId,
    Guid ItemId,
    Guid BatchId,
    string BatchNumber,
    decimal VoidedQuantity) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

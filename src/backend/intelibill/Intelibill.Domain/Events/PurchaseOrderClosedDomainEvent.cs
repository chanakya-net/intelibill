using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record PurchaseOrderClosedDomainEvent(
    Guid ShopId,
    Guid PurchaseOrderId,
    Guid? SupplierId,
    string PurchaseOrderNumber,
    string CloseReason) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

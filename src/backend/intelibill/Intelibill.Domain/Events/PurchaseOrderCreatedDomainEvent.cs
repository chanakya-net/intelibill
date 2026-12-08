using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record PurchaseOrderCreatedDomainEvent(
    Guid ShopId,
    Guid PurchaseOrderId,
    Guid? SupplierId,
    string PurchaseOrderNumber,
    DateOnly? OrderDate,
    DateOnly? ExpectedDeliveryDate) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

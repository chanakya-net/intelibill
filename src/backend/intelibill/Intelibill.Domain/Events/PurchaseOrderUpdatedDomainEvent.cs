using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record PurchaseOrderUpdatedDomainEvent(
    Guid ShopId,
    Guid PurchaseOrderId,
    Guid? SupplierId,
    string PurchaseOrderNumber,
    int LineCount,
    decimal ExpectedTotal) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

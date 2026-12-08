using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record PurchaseOrderReceivedDomainEvent(
    Guid ShopId,
    Guid PurchaseOrderId,
    Guid? SupplierId,
    string PurchaseOrderNumber,
    Guid ReceiptId,
    string ReceiptNumber,
    PurchaseOrderStatus Status,
    int LineCount,
    decimal TotalQuantity,
    decimal TotalPurchaseCost) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

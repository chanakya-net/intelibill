using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record SupplierBillVoidedDomainEvent(
    Guid ShopId,
    Guid SupplierBillId,
    Guid SupplierId,
    SupplierBillDocumentType DocumentType,
    string DocumentNumber,
    decimal DocumentTotal,
    string VoidReason) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

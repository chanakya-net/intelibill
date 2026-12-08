using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record SupplierBillBookedDomainEvent(
    Guid ShopId,
    Guid SupplierBillId,
    Guid SupplierId,
    SupplierBillDocumentType DocumentType,
    SupplierBillSource Source,
    string DocumentNumber,
    DateOnly DocumentDate,
    DateOnly BookingDate,
    int ReturnPeriod,
    decimal TaxableTotal,
    decimal DocumentTotal,
    decimal PayableAmount,
    int LineCount,
    bool ReverseCharge) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

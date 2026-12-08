using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record SaleRecordedDomainEvent(
    Guid ShopId,
    Guid SaleId,
    string InvoiceNumber,
    decimal TotalAmount,
    decimal TotalTaxAmount,
    decimal PaidAmount,
    decimal DueAmount,
    decimal CreditNoteAppliedAmount,
    PaymentMethod PaymentMethod,
    int LineCount,
    DateOnly BusinessDate) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

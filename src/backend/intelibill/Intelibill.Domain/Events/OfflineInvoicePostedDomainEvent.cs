using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record OfflineInvoicePostedDomainEvent(
    Guid ShopId,
    Guid SaleId,
    string InvoiceNumber,
    string? DeviceId,
    string? ClientSaleId,
    decimal TotalAmount,
    decimal TotalTaxAmount,
    decimal PaidAmount,
    decimal DueAmount,
    PaymentMethod PaymentMethod,
    int LineCount,
    DateOnly BusinessDate) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

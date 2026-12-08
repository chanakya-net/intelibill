using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record SaleCancelledDomainEvent(
    Guid ShopId,
    Guid SaleId,
    Guid? CancellationId,
    string InvoiceNumber,
    decimal TotalAmount,
    decimal PaidAmount,
    decimal DueAmount,
    string? Reason) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

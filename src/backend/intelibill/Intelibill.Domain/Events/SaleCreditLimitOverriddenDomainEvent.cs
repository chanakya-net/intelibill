using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record SaleCreditLimitOverriddenDomainEvent(
    Guid ShopId,
    Guid SaleId,
    string InvoiceNumber,
    Guid? CustomerId,
    decimal ObservedExposure,
    decimal CreditLimit,
    decimal DueAmount,
    string Reason) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

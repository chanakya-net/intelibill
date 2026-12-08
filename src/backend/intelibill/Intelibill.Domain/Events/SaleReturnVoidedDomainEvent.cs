using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record SaleReturnVoidedDomainEvent(
    Guid ShopId,
    Guid SaleReturnId,
    Guid SaleId,
    string ReturnNumber,
    decimal TotalRefundAmount,
    string Reason,
    DateOnly VoidedBusinessDate) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

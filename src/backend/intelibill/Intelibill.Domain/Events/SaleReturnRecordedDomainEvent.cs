using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record SaleReturnRecordedDomainEvent(
    Guid ShopId,
    Guid SaleReturnId,
    Guid SaleId,
    string ReturnNumber,
    decimal TotalRefundAmount,
    decimal DueReductionAmount,
    decimal PayoutAmount,
    ReturnPayoutDestination? PayoutDestination,
    decimal TotalTaxAmount,
    int LineCount,
    DateOnly BusinessDate) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

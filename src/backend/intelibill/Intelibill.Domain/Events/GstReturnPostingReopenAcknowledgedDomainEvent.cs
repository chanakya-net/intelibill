using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record GstReturnPostingReopenAcknowledgedDomainEvent(
    Guid ShopId,
    Guid ReturnPeriodId,
    string Gstin,
    GstReturnType ReturnType,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    string? Arn,
    string Reason) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record GstReturnPreparedDomainEvent(
    Guid ShopId,
    Guid ReturnPeriodId,
    string Gstin,
    GstReturnType ReturnType,
    GstPeriodKind PeriodKind,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    string FiguresHash) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

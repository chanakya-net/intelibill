using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record Gstr2bMatchCaseReopenedDomainEvent(
    Guid ShopId,
    Guid CaseId,
    string RecipientGstin,
    int ReturnPeriod,
    Gstr2bCaseAction? PriorResolution,
    Gstr2bMatchOutcome Outcome) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

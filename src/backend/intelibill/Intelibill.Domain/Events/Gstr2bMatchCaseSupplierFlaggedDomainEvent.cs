using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record Gstr2bMatchCaseSupplierFlaggedDomainEvent(
    Guid ShopId,
    Guid CaseId,
    string RecipientGstin,
    int ReturnPeriod,
    Gstr2bMatchOutcome Outcome,
    string? SupplierGstin,
    string Reason) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

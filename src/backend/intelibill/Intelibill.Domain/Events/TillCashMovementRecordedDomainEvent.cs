using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record TillCashMovementRecordedDomainEvent(
    Guid ShopId,
    Guid SessionId,
    Guid MovementId,
    long Sequence,
    string Purpose,
    decimal SignedAmount,
    string? Reason) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

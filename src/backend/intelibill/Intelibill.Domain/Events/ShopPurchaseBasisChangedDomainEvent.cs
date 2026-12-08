using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record ShopPurchaseBasisChangedDomainEvent(
    Guid ShopId,
    string BasisKind,
    string BasisValue,
    DateOnly EffectiveFrom) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

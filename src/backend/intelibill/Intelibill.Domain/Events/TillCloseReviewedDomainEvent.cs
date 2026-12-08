using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record TillCloseReviewedDomainEvent(
    Guid ShopId,
    Guid SessionId,
    Guid CloseId,
    Guid ReviewId,
    decimal Variance,
    string Reason) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

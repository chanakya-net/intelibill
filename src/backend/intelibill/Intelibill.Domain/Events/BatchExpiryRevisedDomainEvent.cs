using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record BatchExpiryRevisedDomainEvent(
    Guid ShopId,
    Guid ItemId,
    Guid BatchId,
    string BatchNumber,
    DateOnly? PreviousExpiryDate,
    DateOnly? NewExpiryDate,
    DateOnly? PreviousManufacturingDate,
    DateOnly? NewManufacturingDate,
    string Reason) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

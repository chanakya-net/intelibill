using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record ShopGstFilingProfileRevisedDomainEvent(
    Guid ShopId,
    Guid RevisionId,
    int Revision,
    DateOnly EffectiveFrom,
    GstFilingFrequency FilingFrequency,
    AggregateTurnoverBand TurnoverBand) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

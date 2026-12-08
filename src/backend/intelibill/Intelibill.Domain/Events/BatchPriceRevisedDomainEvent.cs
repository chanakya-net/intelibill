using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record BatchPriceRevisedDomainEvent(
    Guid ShopId,
    Guid ItemId,
    Guid BatchId,
    string BatchNumber,
    decimal PreviousMrp,
    decimal NewMrp,
    decimal PreviousSalesPrice,
    decimal NewSalesPrice,
    decimal PreviousTaxRatePercent,
    decimal NewTaxRatePercent,
    bool PreviousTaxIncluded,
    bool NewTaxIncluded) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

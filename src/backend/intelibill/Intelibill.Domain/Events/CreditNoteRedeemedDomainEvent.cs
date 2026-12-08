using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record CreditNoteRedeemedDomainEvent(
    Guid ShopId,
    Guid CreditNoteId,
    Guid RedemptionId,
    Guid SaleId,
    string CreditNoteCode,
    decimal RedeemedAmount,
    decimal RemainingBalance) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record PaymentReceiptReversedDomainEvent(
    Guid ShopId,
    Guid ReceiptId,
    Guid ReversalId,
    PaymentPartyType PartyType,
    Guid PartyId,
    decimal Amount,
    string Reason,
    DateOnly BusinessDate) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

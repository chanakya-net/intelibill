using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record PurchaseReceiptReversedDomainEvent(
    Guid ShopId,
    Guid ReversalId,
    Guid ReceiptValueId,
    string Reference,
    decimal Quantity,
    decimal EffectiveAmount,
    DateOnly BusinessDate,
    string Reason) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

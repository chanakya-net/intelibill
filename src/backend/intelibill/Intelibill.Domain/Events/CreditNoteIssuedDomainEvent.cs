using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record CreditNoteIssuedDomainEvent(
    Guid ShopId,
    Guid CreditNoteId,
    Guid SaleReturnId,
    string CreditNoteCode,
    decimal OriginalAmount,
    string Reason,
    DateTimeOffset? ExpiresAt) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

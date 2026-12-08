using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record CreditNoteVoidedDomainEvent(
    Guid ShopId,
    Guid CreditNoteId,
    Guid SaleReturnId,
    string CreditNoteCode,
    decimal OriginalAmount,
    decimal VoidedBalance,
    string Reason) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

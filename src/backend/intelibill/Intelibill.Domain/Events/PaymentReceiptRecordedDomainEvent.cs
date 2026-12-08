using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record PaymentReceiptRecordedDomainEvent(
    Guid ShopId,
    Guid ReceiptId,
    PaymentPartyType PartyType,
    Guid PartyId,
    decimal Amount,
    ReceiptTenderMethod Method,
    DateOnly BusinessDate,
    Guid? BankAccountId) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

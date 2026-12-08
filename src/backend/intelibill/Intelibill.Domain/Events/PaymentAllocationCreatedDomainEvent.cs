using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record PaymentAllocationCreatedDomainEvent(
    Guid ShopId,
    Guid AllocationId,
    Guid ReceiptId,
    PaymentAllocationTargetType TargetType,
    Guid TargetId,
    decimal Amount) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

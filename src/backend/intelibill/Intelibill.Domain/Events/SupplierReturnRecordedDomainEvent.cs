using Intelibill.Domain.Common;

namespace Intelibill.Domain.Events;

public sealed record SupplierReturnRecordedDomainEvent(
    Guid ShopId,
    Guid SupplierReturnId,
    Guid SupplierId,
    string ReturnNumber,
    DateOnly BusinessDate,
    string Reason) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

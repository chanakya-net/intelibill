using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record ReconciliationCaseEscalatedDomainEvent(
    Guid ShopId,
    Guid IssueId,
    Guid? SaleId,
    string DeviceId,
    string ClientSaleId,
    string? InvoiceNumber,
    ReconciliationIssueType IssueType,
    string IssueCode) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

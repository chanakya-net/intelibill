using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record ReconciliationIssueRaisedDomainEvent(
    Guid ShopId,
    Guid IssueId,
    Guid? SaleId,
    Guid? OfflineSubmissionId,
    string DeviceId,
    string ClientSaleId,
    string? InvoiceNumber,
    ReconciliationIssueType IssueType,
    string IssueCode) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

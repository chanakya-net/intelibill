using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record ReconciliationCaseResolvedDomainEvent(
    Guid ShopId,
    Guid IssueId,
    Guid? SaleId,
    string DeviceId,
    string ClientSaleId,
    string? InvoiceNumber,
    ReconciliationIssueType IssueType,
    string IssueCode,
    ReconciliationAction Resolution,
    string Reason,
    Guid? LinkedOperationId,
    Guid? ResolutionStockTransactionId) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

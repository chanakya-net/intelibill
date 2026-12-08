using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Events;

public sealed record Gstr2bStatementImportedDomainEvent(
    Guid ShopId,
    Guid ImportId,
    string RecipientGstin,
    int ReturnPeriod,
    int ImportVersion,
    Gstr2bSourceFormat SourceFormat,
    int DocumentCount,
    decimal TotalTaxable,
    decimal TotalIgst,
    decimal TotalCgst,
    decimal TotalSgst,
    decimal TotalCess,
    string ContentSha256) : IAuditOnlyDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public DateTimeOffset OccurredOn { get; } = DateTimeOffset.UtcNow;
}

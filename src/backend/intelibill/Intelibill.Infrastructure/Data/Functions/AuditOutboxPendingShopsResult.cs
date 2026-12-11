namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class AuditOutboxPendingShopsResult
{
    public Guid? ShopId { get; set; }
    public DateTimeOffset? OldestOccurredAt { get; set; }
}

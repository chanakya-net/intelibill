namespace Intelibill.Infrastructure.Data.Audit;

/// <summary>
/// Persistence entity for <c>public.audit_outbox</c>. Written in the business transaction
/// (or as a single statement for sensitive reads) and drained by <c>AuditShipper</c>.
/// </summary>
public sealed class AuditOutboxEntry
{
    public long Id { get; private set; }

    public Guid EventId { get; private set; }

    public Guid ShopId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public string Payload { get; private set; } = string.Empty;

    private AuditOutboxEntry()
    {
    }

    public static AuditOutboxEntry Create(
        Guid eventId,
        Guid shopId,
        DateTimeOffset occurredAt,
        string payload) =>
        new()
        {
            EventId = eventId,
            ShopId = shopId,
            OccurredAt = occurredAt.ToUniversalTime(),
            Payload = payload,
        };
}

namespace Intelibill.Infrastructure.Data.Audit;

/// <summary>
/// Persistence entity for <c>public.identity_audit_outbox</c>. Holds global account- and
/// identity-scoped audit events written inside identity transactions (or single-statement
/// account-scoped billing downloads) and drained by <c>IdentityAuditShipper</c>.
/// </summary>
public sealed class IdentityAuditOutboxEntry
{
    public long Id { get; private set; }

    public Guid UserId { get; private set; }

    public Guid EventId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public string Payload { get; private set; } = string.Empty;

    private IdentityAuditOutboxEntry()
    {
    }

    public static IdentityAuditOutboxEntry Create(
        Guid eventId,
        Guid userId,
        DateTimeOffset occurredAt,
        string payload) =>
        new()
        {
            EventId = eventId,
            UserId = userId,
            OccurredAt = occurredAt.ToUniversalTime(),
            Payload = payload,
        };
}

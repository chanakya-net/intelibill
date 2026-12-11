using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.Audit;

/// <summary>
/// Writes one account- or identity-scoped audit event directly through
/// <c>ApplicationDbContext.Database.ExecuteSqlAsync</c> (no change tracker, no transaction).
/// Used by <c>AuditedReadFilter</c> for account-scoped sensitive reads (billing document and
/// payment confirmation downloads) where there is no unit of work to join.
/// </summary>
internal sealed class IdentityAuditOutboxWriter(ApplicationDbContext db) : IIdentityAuditOutboxWriter
{
    public async Task WriteAsync(
        SerializedIdentityAuditEvent auditEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);

        // Raw SQL reason: The audit-read outbox write must remain one autocommit statement on its existing connection.
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO public.identity_audit_outbox (event_id, user_id, occurred_at, payload)
            VALUES ({auditEvent.EventId}, {auditEvent.UserId}, {auditEvent.OccurredAt.ToUniversalTime()}, {auditEvent.PayloadJson})
            """,
            cancellationToken);
    }
}

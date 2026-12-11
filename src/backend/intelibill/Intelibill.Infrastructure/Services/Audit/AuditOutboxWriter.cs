using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.Audit;

/// <summary>
/// Writes one audit event directly through <c>ApplicationDbContext.Database.ExecuteSqlAsync</c>
/// (no change tracker, no transaction). Used by <c>AuditedReadFilter</c> for sensitive reads
/// where there is no unit of work to join; <c>TenantContextCommandInterceptor</c> prepends
/// <c>set_config</c> in the same round trip so forced RLS is enforced.
/// </summary>
internal sealed class AuditOutboxWriter(ApplicationDbContext db) : IAuditOutboxWriter
{
    public async Task WriteAsync(
        SerializedAuditEvent auditEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);

        // Raw SQL reason: The audit-read outbox write must remain one autocommit statement on its existing connection.
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO public.audit_outbox (event_id, shop_id, occurred_at, payload)
            VALUES ({auditEvent.EventId}, {auditEvent.ShopId}, {auditEvent.OccurredAt.ToUniversalTime()}, {auditEvent.PayloadJson})
            """,
            cancellationToken);
    }
}

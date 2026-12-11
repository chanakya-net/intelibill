using Microsoft.EntityFrameworkCore;
using Intelibill.Infrastructure.Data.Functions;

namespace Intelibill.Infrastructure.Data;

#pragma warning disable CA1506 // Keep entity mappings on the same EF context.
public partial class ApplicationDbContext
#pragma warning restore CA1506
{

    [DbFunction("audit_outbox_pending_shops", "public")]
    internal IQueryable<AuditOutboxPendingShopsResult> AuditOutboxPendingShops(
        Guid? argument0) => FromExpression(() => AuditOutboxPendingShops(argument0));
}

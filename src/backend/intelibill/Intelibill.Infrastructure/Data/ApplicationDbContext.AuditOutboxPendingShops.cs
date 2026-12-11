using Microsoft.EntityFrameworkCore;
using Intelibill.Infrastructure.Data.Functions;

namespace Intelibill.Infrastructure.Data;

public partial class ApplicationDbContext
{

    [DbFunction("audit_outbox_pending_shops", "public")]
    internal IQueryable<AuditOutboxPendingShopsResult> AuditOutboxPendingShops(
        Guid? argument0) => FromExpression(() => AuditOutboxPendingShops(argument0));
}

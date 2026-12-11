using Microsoft.EntityFrameworkCore;
using Intelibill.Infrastructure.Data.Functions;

namespace Intelibill.Infrastructure.Data;

public partial class ApplicationDbContext
{

    [DbFunction("due_merchant_entitlement_reconciliation", "public")]
    internal IQueryable<DueMerchantEntitlementReconciliationResult> DueMerchantEntitlementReconciliation(
        DateTimeOffset? argument0) => FromExpression(() => DueMerchantEntitlementReconciliation(argument0));
}

using Microsoft.EntityFrameworkCore;
using Intelibill.Infrastructure.Data.Functions;

namespace Intelibill.Infrastructure.Data;

public partial class ApplicationDbContext
{

    [DbFunction("pending_shop_affiliation_decisions", "public")]
    internal IQueryable<PendingShopAffiliationDecisionsResult> PendingShopAffiliationDecisions(
        Guid? argument0) => FromExpression(() => PendingShopAffiliationDecisions(argument0));
}

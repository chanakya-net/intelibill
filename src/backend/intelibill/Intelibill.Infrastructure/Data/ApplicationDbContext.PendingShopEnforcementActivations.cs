using Microsoft.EntityFrameworkCore;
using Intelibill.Infrastructure.Data.Functions;

namespace Intelibill.Infrastructure.Data;

public partial class ApplicationDbContext
{

    [DbFunction("pending_shop_enforcement_activations", "public")]
    internal IQueryable<PendingShopEnforcementActivationsResult> PendingShopEnforcementActivations() => FromExpression(
        () => PendingShopEnforcementActivations());
}

using Microsoft.EntityFrameworkCore;
using Intelibill.Infrastructure.Data.Functions;

namespace Intelibill.Infrastructure.Data;

public partial class ApplicationDbContext
{

    [DbFunction("pending_shop_trial_consents", "public")]
    internal IQueryable<PendingShopTrialConsentsResult> PendingShopTrialConsents(
        Guid? argument0) => FromExpression(() => PendingShopTrialConsents(argument0));
}

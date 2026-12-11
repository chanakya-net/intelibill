using Microsoft.EntityFrameworkCore;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("lock_billing_removal_target", "public")]
    internal IQueryable<LockBillingRemovalTargetResult> LockBillingRemovalTarget(
        Guid? argument0) => FromExpression(() => LockBillingRemovalTarget(argument0));
}

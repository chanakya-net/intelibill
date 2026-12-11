using Microsoft.EntityFrameworkCore;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("refund_target_shops", "public")]
    internal IQueryable<RefundTargetShopsResult> RefundTargetShops(
        Guid? argument0,
        Guid? argument1,
        DateTimeOffset? argument2) => FromExpression(() => RefundTargetShops(argument0, argument1, argument2));
}

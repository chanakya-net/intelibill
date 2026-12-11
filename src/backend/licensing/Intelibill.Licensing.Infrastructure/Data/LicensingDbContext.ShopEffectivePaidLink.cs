using Microsoft.EntityFrameworkCore;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("shop_effective_paid_link", "public")]
    internal IQueryable<ShopEffectivePaidLinkResult> ShopEffectivePaidLink(
        Guid? argument0,
        Guid? argument1,
        Guid? argument2,
        DateTimeOffset? argument3) => FromExpression(() => ShopEffectivePaidLink(argument0, argument1, argument2, argument3));
}

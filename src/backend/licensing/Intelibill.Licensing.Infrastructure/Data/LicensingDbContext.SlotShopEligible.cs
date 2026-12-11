using Microsoft.EntityFrameworkCore;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("slot_shop_eligible", "public")]
    internal static bool? SlotShopEligibleValue(
        Guid? argument0,
        Guid? argument1,
        DateTimeOffset? argument2,
        DateTimeOffset? argument3) => throw new InvalidOperationException("Use only in database queries.");

    internal IQueryable<SlotShopEligibleResult> SlotShopEligible(
        Guid? argument0,
        Guid? argument1,
        DateTimeOffset? argument2,
        DateTimeOffset? argument3) =>
        FromExpression(
            SingleValueQuery
        .Select(
            () => new SlotShopEligibleResult
            {
                Value = SlotShopEligibleValue(argument0, argument1, argument2, argument3)
            }));
}

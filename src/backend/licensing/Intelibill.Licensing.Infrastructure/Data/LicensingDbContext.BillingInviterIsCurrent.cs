using Microsoft.EntityFrameworkCore;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("billing_inviter_is_current", "public")]
    internal static bool? BillingInviterIsCurrentValue(
        Guid? argument0) => throw new InvalidOperationException("Use only in database queries.");

    internal IQueryable<BillingInviterIsCurrentResult> BillingInviterIsCurrent(
        Guid? argument0) =>
        FromExpression(
            SingleValueQuery
        .Select(
            () => new BillingInviterIsCurrentResult
            {
                Value = BillingInviterIsCurrentValue(argument0)
            }));
}

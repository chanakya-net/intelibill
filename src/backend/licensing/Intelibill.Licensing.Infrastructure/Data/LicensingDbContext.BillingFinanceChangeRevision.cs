using Microsoft.EntityFrameworkCore;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("billing_finance_change_revision", "public")]
    internal static long? BillingFinanceChangeRevisionValue(
        Guid? argument0,
        Guid? argument1) => throw new InvalidOperationException("Use only in database queries.");

    internal IQueryable<BillingFinanceChangeRevisionResult> BillingFinanceChangeRevision(
        Guid? argument0,
        Guid? argument1) =>
        FromExpression(
            SingleValueQuery
        .Select(
            () => new BillingFinanceChangeRevisionResult
            {
                Value = BillingFinanceChangeRevisionValue(argument0, argument1)
            }));
}

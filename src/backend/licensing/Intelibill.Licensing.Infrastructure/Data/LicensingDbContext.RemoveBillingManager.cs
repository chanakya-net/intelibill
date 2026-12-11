using Microsoft.EntityFrameworkCore;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

#pragma warning disable IB1004 // Keep the database function signature and parameter order.
    [DbFunction("remove_billing_manager", "public")]
    internal static bool? RemoveBillingManagerValue(
        Guid? argument0,
        int? argument1,
        Guid? argument2,
        Guid? argument3,
        byte[]? argument4,
        string? argument5,
        DateTimeOffset? argument6) => throw new InvalidOperationException("Use only in database queries.");
#pragma warning restore IB1004

#pragma warning disable IB1004 // Keep the database function signature and parameter order.
    internal IQueryable<RemoveBillingManagerResult> RemoveBillingManager(
        Guid? argument0,
        int? argument1,
        Guid? argument2,
        Guid? argument3,
        byte[]? argument4,
        string? argument5,
        DateTimeOffset? argument6) =>
#pragma warning restore IB1004
        FromExpression(
            SingleValueQuery
        .Select(
            () => new RemoveBillingManagerResult
            {
                Value = RemoveBillingManagerValue(argument0, argument1, argument2, argument3, argument4, argument5, argument6)
            }));
}

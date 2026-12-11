using Microsoft.EntityFrameworkCore;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

#pragma warning disable CA1506 // Keep entity mappings on the same EF context.
public sealed partial class LicensingDbContext
#pragma warning restore CA1506
{

#pragma warning disable IB1004 // Keep the database function signature and parameter order.
    [DbFunction("accept_billing_ownership_transfer", "public")]
    internal static bool? AcceptBillingOwnershipTransferValue(
        Guid? argument0,
        Guid? argument1,
        Guid? argument2,
        Guid? argument3,
        byte[]? argument4,
        string? argument5,
        DateTimeOffset? argument6) => throw new InvalidOperationException("Use only in database queries.");
#pragma warning restore IB1004

#pragma warning disable IB1004 // Keep the database function signature and parameter order.
    internal IQueryable<AcceptBillingOwnershipTransferResult> AcceptBillingOwnershipTransfer(
        Guid? argument0,
        Guid? argument1,
        Guid? argument2,
        Guid? argument3,
        byte[]? argument4,
        string? argument5,
        DateTimeOffset? argument6) =>
#pragma warning restore IB1004
        FromExpression(
            SingleValueQuery
        .Select(
            () => new AcceptBillingOwnershipTransferResult
            {
                Value = AcceptBillingOwnershipTransferValue(argument0, argument1, argument2, argument3, argument4, argument5, argument6)
            }));
}

using Microsoft.EntityFrameworkCore;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

#pragma warning disable IB1004 // Keep the database function signature and parameter order.
    [DbFunction("issue_billing_ownership_transfer", "public")]
    internal static bool? IssueBillingOwnershipTransferValue(
        Guid? argument0,
        Guid? argument1,
        int? argument2,
        Guid? argument3,
        Guid? argument4,
        byte[]? argument5,
        string? argument6,
        string? argument7,
        DateTimeOffset? argument8,
        DateTimeOffset? argument9) => throw new InvalidOperationException("Use only in database queries.");
#pragma warning restore IB1004

#pragma warning disable IB1004 // Keep the database function signature and parameter order.
    internal IQueryable<IssueBillingOwnershipTransferResult> IssueBillingOwnershipTransfer(
        Guid? argument0,
        Guid? argument1,
        int? argument2,
        Guid? argument3,
        Guid? argument4,
        byte[]? argument5,
        string? argument6,
        string? argument7,
        DateTimeOffset? argument8,
        DateTimeOffset? argument9) =>
#pragma warning restore IB1004
        FromExpression(
            SingleValueQuery
        .Select(
            () => new IssueBillingOwnershipTransferResult
            {
                Value = IssueBillingOwnershipTransferValue(
            argument0,
            argument1,
            argument2,
            argument3,
            argument4,
            argument5,
            argument6,
            argument7,
            argument8,
            argument9)
            }));
}

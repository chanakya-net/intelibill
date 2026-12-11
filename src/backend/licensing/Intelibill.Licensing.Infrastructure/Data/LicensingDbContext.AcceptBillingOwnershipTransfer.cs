using Microsoft.EntityFrameworkCore;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("accept_billing_ownership_transfer", "public")]
    internal static bool? AcceptBillingOwnershipTransferValue(
        Guid? argument0,
        Guid? argument1,
        Guid? argument2,
        Guid? argument3,
        byte[]? argument4,
        string? argument5,
        DateTimeOffset? argument6) => throw new InvalidOperationException("Use only in database queries.");

    internal IQueryable<AcceptBillingOwnershipTransferResult> AcceptBillingOwnershipTransfer(
        Guid? argument0,
        Guid? argument1,
        Guid? argument2,
        Guid? argument3,
        byte[]? argument4,
        string? argument5,
        DateTimeOffset? argument6) =>
        FromExpression(
            SingleValueQuery
        .Select(
            () => new AcceptBillingOwnershipTransferResult
            {
                Value = AcceptBillingOwnershipTransferValue(argument0, argument1, argument2, argument3, argument4, argument5, argument6)
            }));
}

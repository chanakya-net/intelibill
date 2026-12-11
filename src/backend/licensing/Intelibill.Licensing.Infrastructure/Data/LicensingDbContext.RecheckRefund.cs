using Microsoft.EntityFrameworkCore;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("recheck_refund", "public")]
    internal static bool? RecheckRefundValue(
        Guid? argument0,
        Guid? argument1,
        DateTimeOffset? argument2,
        string? argument3) => throw new InvalidOperationException("Use only in database queries.");

    internal IQueryable<RecheckRefundResult> RecheckRefund(
        Guid? argument0,
        Guid? argument1,
        DateTimeOffset? argument2,
        string? argument3) =>
        FromExpression(
            SingleValueQuery
        .Select(
            () => new RecheckRefundResult
            {
                Value = RecheckRefundValue(argument0, argument1, argument2, argument3)
            }));
}

using Microsoft.EntityFrameworkCore;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("finish_refund", "public")]
    internal static Guid? FinishRefundValue(
        Guid? argument0,
        DateTimeOffset? argument1,
        string? argument2,
        string? argument3,
        string? argument4) => throw new InvalidOperationException("Use only in database queries.");

    internal IQueryable<FinishRefundResult> FinishRefund(
        Guid? argument0,
        DateTimeOffset? argument1,
        string? argument2,
        string? argument3,
        string? argument4) =>
        FromExpression(
            SingleValueQuery
        .Select(
            () => new FinishRefundResult
            {
                Value = FinishRefundValue(argument0, argument1, argument2, argument3, argument4)
            }));
}

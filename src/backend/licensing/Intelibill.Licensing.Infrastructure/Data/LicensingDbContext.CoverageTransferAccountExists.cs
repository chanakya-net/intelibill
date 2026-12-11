using Microsoft.EntityFrameworkCore;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("coverage_transfer_account_exists", "public")]
    internal static bool? CoverageTransferAccountExistsValue(
        Guid? argument0) => throw new InvalidOperationException("Use only in database queries.");

    internal IQueryable<CoverageTransferAccountExistsResult> CoverageTransferAccountExists(
        Guid? argument0) =>
        FromExpression(
            SingleValueQuery
        .Select(
            () => new CoverageTransferAccountExistsResult
            {
                Value = CoverageTransferAccountExistsValue(argument0)
            }));
}

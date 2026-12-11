using Microsoft.EntityFrameworkCore;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("claim_refund", "public")]
    internal IQueryable<ClaimRefundResult> ClaimRefund(
        DateTimeOffset? argument0,
        Guid? argument1) => FromExpression(() => ClaimRefund(argument0, argument1));
}

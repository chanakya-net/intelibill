using Microsoft.EntityFrameworkCore;
using Intelibill.Infrastructure.Data.Functions;

namespace Intelibill.Infrastructure.Data;

public partial class ApplicationDbContext
{
    [DbFunction("claimable_gst_catalogue_scan_shops", "public")]
    internal IQueryable<ClaimableGstCatalogueScanShopsResult> ClaimableGstCatalogueScanShops(
        DateTimeOffset? argument0,
        Guid? argument1) => FromExpression(() => ClaimableGstCatalogueScanShops(argument0, argument1));
}

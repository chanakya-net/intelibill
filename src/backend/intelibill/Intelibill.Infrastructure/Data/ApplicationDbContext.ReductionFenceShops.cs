using Microsoft.EntityFrameworkCore;
using Intelibill.Infrastructure.Data.Functions;

namespace Intelibill.Infrastructure.Data;

public partial class ApplicationDbContext
{

    [DbFunction("reduction_fence_shops", "public")]
    internal IQueryable<ReductionFenceShopsResult> ReductionFenceShops(
        Guid? argument0,
        Guid? argument1) => FromExpression(() => ReductionFenceShops(argument0, argument1));
}

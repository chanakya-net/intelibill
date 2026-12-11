using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("reduction_review_settled", "public")]
    internal static bool? ReductionReviewSettledValue(
        Guid? argument0,
        Guid? argument1) => throw new InvalidOperationException("Use only in database queries.");
}

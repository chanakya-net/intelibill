using Microsoft.EntityFrameworkCore;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("due_scheduled_capacity_reductions", "public")]
    internal IQueryable<DueScheduledCapacityReductionsResult> DueScheduledCapacityReductions(
        DateTimeOffset? argument0) => FromExpression(() => DueScheduledCapacityReductions(argument0));
}

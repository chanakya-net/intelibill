using Microsoft.EntityFrameworkCore;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("due_notification_planning", "public")]
    internal IQueryable<DueNotificationPlanningResult> DueNotificationPlanning(
        DateTimeOffset? argument0,
        Guid? argument1,
        int? argument2) => FromExpression(() => DueNotificationPlanning(argument0, argument1, argument2));
}

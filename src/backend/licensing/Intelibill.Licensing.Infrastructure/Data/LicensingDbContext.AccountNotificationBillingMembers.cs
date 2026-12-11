using Microsoft.EntityFrameworkCore;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("account_notification_billing_members", "public")]
    internal IQueryable<AccountNotificationBillingMembersResult> AccountNotificationBillingMembers(
        Guid? argument0,
        Guid? argument1,
        int? argument2) =>
        FromExpression(() => AccountNotificationBillingMembers(argument0, argument1, argument2));
}

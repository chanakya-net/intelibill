using Microsoft.EntityFrameworkCore;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("billing_removed_member_actor", "public")]
    internal static Guid? BillingRemovedMemberActorValue(
        Guid? argument0) => throw new InvalidOperationException("Use only in database queries.");

    internal IQueryable<BillingRemovedMemberActorResult> BillingRemovedMemberActor(
        Guid? argument0) =>
        FromExpression(
            SingleValueQuery
        .Select(
            () => new BillingRemovedMemberActorResult
            {
                Value = BillingRemovedMemberActorValue(argument0)
            }));
}

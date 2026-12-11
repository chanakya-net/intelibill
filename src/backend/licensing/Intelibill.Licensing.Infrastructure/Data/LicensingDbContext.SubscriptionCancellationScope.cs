using Microsoft.EntityFrameworkCore;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("subscription_cancellation_scope", "public")]
    internal IQueryable<SubscriptionCancellationScopeResult> SubscriptionCancellationScope(
        Guid? argument0,
        Guid? argument1) => FromExpression(() => SubscriptionCancellationScope(argument0, argument1));
}

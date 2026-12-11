using Microsoft.EntityFrameworkCore;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("due_entitlement_verification", "public")]
    internal IQueryable<DueEntitlementVerificationResult> DueEntitlementVerification(
        DateTimeOffset? argument0) => FromExpression(() => DueEntitlementVerification(argument0));
}

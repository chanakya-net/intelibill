using Microsoft.EntityFrameworkCore;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("claim_gateway_inbox_event", "public")]
    internal IQueryable<ClaimGatewayInboxEventResult> ClaimGatewayInboxEvent(
        DateTimeOffset? argument0,
        Guid? argument1) => FromExpression(() => ClaimGatewayInboxEvent(argument0, argument1));
}

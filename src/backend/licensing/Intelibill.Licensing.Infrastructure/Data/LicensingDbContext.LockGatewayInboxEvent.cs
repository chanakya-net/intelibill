using Microsoft.EntityFrameworkCore;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("lock_gateway_inbox_event", "public")]
    internal static bool? LockGatewayInboxEventValue(
        Guid? argument0,
        Guid? argument1,
        DateTimeOffset? argument2) => throw new InvalidOperationException("Use only in database queries.");

    internal IQueryable<LockGatewayInboxEventResult> LockGatewayInboxEvent(
        Guid? argument0,
        Guid? argument1,
        DateTimeOffset? argument2) =>
        FromExpression(
            SingleValueQuery
        .Select(
            () => new LockGatewayInboxEventResult
            {
                Value = LockGatewayInboxEventValue(argument0, argument1, argument2)
            }));
}

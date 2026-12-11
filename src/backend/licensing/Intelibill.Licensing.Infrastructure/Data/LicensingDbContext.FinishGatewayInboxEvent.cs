using Microsoft.EntityFrameworkCore;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("finish_gateway_inbox_event", "public")]
    internal static bool? FinishGatewayInboxEventValue(
        Guid? argument0,
        Guid? argument1,
        DateTimeOffset? argument2,
        string? argument3,
        string? argument4,
        bool? argument5) => throw new InvalidOperationException("Use only in database queries.");

    internal IQueryable<FinishGatewayInboxEventResult> FinishGatewayInboxEvent(
        Guid? argument0,
        Guid? argument1,
        DateTimeOffset? argument2,
        string? argument3,
        string? argument4,
        bool? argument5) =>
        FromExpression(
            SingleValueQuery
        .Select(
            () => new FinishGatewayInboxEventResult
            {
                Value = FinishGatewayInboxEventValue(argument0, argument1, argument2, argument3, argument4, argument5)
            }));
}

using Microsoft.EntityFrameworkCore;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Infrastructure.Data.Functions;

namespace Intelibill.Infrastructure.Data;

public partial class ApplicationDbContext
{

    [DbFunction("replacement_outgoing_released", "public")]
    internal static bool? ReplacementOutgoingReleasedValue(
        Guid? argument0,
        DateTimeOffset? argument1) => throw new InvalidOperationException("Use only in database queries.");

    internal IQueryable<ReplacementOutgoingReleasedResult> ReplacementOutgoingReleased(
        Guid? argument0,
        DateTimeOffset? argument1) =>
        FromExpression(
            SingleValueQuery
        .Select(
            () => new ReplacementOutgoingReleasedResult
            {
                Value = ReplacementOutgoingReleasedValue(argument0, argument1)
            }));
}

using Microsoft.EntityFrameworkCore;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Infrastructure.Data.Functions;

namespace Intelibill.Infrastructure.Data;

public partial class ApplicationDbContext
{

    [DbFunction("exception_outgoing_released", "public")]
    internal static bool? ExceptionOutgoingReleasedValue(
        Guid? argument0,
        long? argument1,
        DateTimeOffset? argument2) => throw new InvalidOperationException("Use only in database queries.");

    internal IQueryable<ExceptionOutgoingReleasedResult> ExceptionOutgoingReleased(
        Guid? argument0,
        long? argument1,
        DateTimeOffset? argument2) =>
        FromExpression(
            SingleValueQuery
        .Select(
            () => new ExceptionOutgoingReleasedResult
            {
                Value = ExceptionOutgoingReleasedValue(argument0, argument1, argument2)
            }));
}

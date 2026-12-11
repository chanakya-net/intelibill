using Microsoft.EntityFrameworkCore;
using Intelibill.Infrastructure.Data.Functions;

namespace Intelibill.Infrastructure.Data;

public partial class ApplicationDbContext
{

    [DbFunction("exception_fence_inspect", "public")]
    internal IQueryable<ExceptionFenceInspectResult> ExceptionFenceInspect(
        Guid? argument0,
        Guid? argument1,
        Guid? argument2,
        long? argument3,
        string? argument4,
        Guid? argument5,
        Guid? argument6,
        Guid? argument7,
        Guid? argument8,
        Guid? argument9,
        Guid? argument10,
        int? argument11,
        DateTimeOffset? argument12) =>
        FromExpression(
            () => ExceptionFenceInspect(
            argument0,
            argument1,
            argument2,
            argument3,
            argument4,
            argument5,
            argument6,
            argument7,
            argument8,
            argument9,
            argument10,
            argument11,
            argument12));
}

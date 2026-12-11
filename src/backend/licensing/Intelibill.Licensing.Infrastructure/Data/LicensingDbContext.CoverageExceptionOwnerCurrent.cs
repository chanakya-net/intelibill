using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("coverage_exception_owner_current", "public")]
    internal static bool? CoverageExceptionOwnerCurrentValue(
        Guid? argument0,
        Guid? argument1) => throw new InvalidOperationException("Use only in database queries.");
}

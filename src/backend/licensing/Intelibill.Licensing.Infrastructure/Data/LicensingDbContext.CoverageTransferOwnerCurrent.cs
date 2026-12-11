using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("coverage_transfer_owner_current", "public")]
    internal static bool? CoverageTransferOwnerCurrentValue(
        Guid? argument0,
        Guid? argument1,
        Guid? argument2,
        long? argument3) => throw new InvalidOperationException("Use only in database queries.");
}

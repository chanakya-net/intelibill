using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("replacement_owner_current", "public")]
    internal static bool? ReplacementOwnerCurrentValue(
        Guid? argument0,
        Guid? argument1) => throw new InvalidOperationException("Use only in database queries.");
}

using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("term_effective_access_end", "public")]
    internal static DateTimeOffset? TermEffectiveAccessEndValue(
        Guid? argument0,
        Guid? argument1) => throw new InvalidOperationException("Use only in database queries.");
}

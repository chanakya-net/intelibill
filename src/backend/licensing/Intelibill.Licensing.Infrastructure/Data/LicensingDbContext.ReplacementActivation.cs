using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("replacement_activation", "public")]
    internal static string? ReplacementActivationValue(
        Guid? argument0,
        DateTimeOffset? argument1) => throw new InvalidOperationException("Use only in database queries.");
}

using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("normalize", IsBuiltIn = true)]
    public static string Normalize(string value) => throw new InvalidOperationException("Use only in database queries.");

    [DbFunction("lower", IsBuiltIn = true)]
    public static string Lower(string value) => throw new InvalidOperationException("Use only in database queries.");

    [DbFunction("upper", IsBuiltIn = true)]
    public static string Upper(string value) => throw new InvalidOperationException("Use only in database queries.");
}

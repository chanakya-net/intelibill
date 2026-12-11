using Microsoft.EntityFrameworkCore;
using Intelibill.Shared.Web.Persistence;

namespace Intelibill.Infrastructure.Data;

public partial class ApplicationDbContext
{

    [DbFunction("take_merchant_licence_fence", "public")]
    internal static string? TakeMerchantLicenceFenceValue(
        Guid? argument0,
        Guid? argument1,
        bool? argument2) => throw new InvalidOperationException("Use only in database queries.");

    // PostgreSQL void has no CLR materializer. Test it for NULL on the server so the existing function executes once.
    internal IQueryable<bool> TakeMerchantLicenceFence(
        Guid? argument0,
        Guid? argument1,
        bool? argument2) =>
        FromExpression(
            SingleValueQuery
        .Select(() => TakeMerchantLicenceFenceValue(argument0, argument1, argument2) == null));
}

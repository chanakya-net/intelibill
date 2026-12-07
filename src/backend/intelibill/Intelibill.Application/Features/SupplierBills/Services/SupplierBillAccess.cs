using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.SupplierBills.Services;

internal static class SupplierBillAccess
{
    public static async Task<Error?> VerifyAsync(this IShopRepository shops, Guid actor, Guid shop, CancellationToken ct) =>
        await shops.GetActiveRoleAsync(actor, shop, ct) switch
        {
            ShopRole.Owner or ShopRole.Manager => null,
            null => Errors.Shop.MembershipNotFound,
            _ => Errors.SupplierBill.Forbidden,
        };

    public static async Task<Error?> VerifyOwnerAsync(this IShopRepository shops, Guid actor, Guid shop, CancellationToken ct) =>
        await shops.GetActiveRoleAsync(actor, shop, ct) switch
        {
            ShopRole.Owner => null,
            null => Errors.Shop.MembershipNotFound,
            _ => Errors.SupplierBill.VoidForbidden,
        };
}

using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Shops.PurchaseBasis;

public sealed class GetShopPurchaseBasisQueryHandler(IShopRepository shops)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<ShopPurchaseBasisDto>> HandleAsync(GetShopPurchaseBasisQuery query, CancellationToken ct)
    {
        var role = await shops.GetActiveRoleAsync(query.ActorId, query.ShopId, ct);
        if (role is not (ShopRole.Owner or ShopRole.Manager))
        {
            return Errors.Supplier.UserIsNotOwnerOrManager;
        }

        var shop = await shops.GetByIdAsync(query.ShopId, ct);
        return shop is null ? Errors.Shop.ShopNotFound : ShopPurchaseBasisDto.From(shop);
    }
#pragma warning restore CA1062
}

using Intelibill.Application.Common.Security;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Shops.PurchaseBasis;

public sealed record ShopPurchaseBasisDto(
    SupplierPayableBasis SupplierPayableBasis,
    DateOnly? SupplierPayableBasisSince,
    InventoryCostBasis InventoryCostBasis,
    DateOnly? InventoryCostBasisSince)
{
    internal static ShopPurchaseBasisDto From(Shop shop) =>
        new(shop.SupplierPayableBasis, shop.SupplierPayableBasisSince, shop.InventoryCostBasis, shop.InventoryCostBasisSince);
}

public sealed record GetShopPurchaseBasisQuery(Guid ShopId, Guid ActorId);

public sealed record SwitchShopPurchaseBasisCommand(
    Guid ShopId,
    Guid ActorId,
    FinancialOperationType Operation,
    DateOnly? EffectiveFrom,
    string OperationKey,
    SessionClaims? Session);

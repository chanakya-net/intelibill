using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Shops.TallySettings;

public sealed class GetShopTallySettingsQueryHandler(
    IShopRepository shops,
    IShopTallySettingsRepository repository)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<ShopTallySettingsDto>> HandleAsync(
        GetShopTallySettingsQuery query,
        CancellationToken ct)
    {
        if (query.ShopId != query.ActiveShopId)
        {
            return Errors.Shop.MembershipNotFound;
        }

        var role = await shops.GetActiveRoleAsync(query.ActorUserId, query.ShopId, ct);
        if (role is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (role is not (ShopRole.Owner or ShopRole.Manager))
        {
            return Errors.Shop.AccessDenied;
        }

        var saved = await repository.GetAsync(query.ShopId, ct);
        return ShopTallySettingsDto.From(query.ShopId, saved);
    }
#pragma warning restore CA1062
}

using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Time;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.Policies;

namespace Intelibill.Application.Features.Shops.GstFilingProfile;

public sealed class GetGstFilingProfileQueryHandler(
    IShopRepository shops,
    IShopGstFilingProfileRepository profiles,
    IUserRepository users,
    IBusinessClock clock)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<GstFilingProfileDto>> HandleAsync(
        GetGstFilingProfileQuery query,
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

        var shop = await shops.GetCurrentForSetupAsync(query.ShopId, ct);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        var revisions = await profiles.ListAsync(query.ShopId, ct);
        var history = new GstFilingProfileHistory(revisions);
        var displayNames = await LoadDisplayNamesAsync(query.ShopId, history, ct);
        var today = clock.Today(shop.BusinessTimeZoneId);

        return GstFilingProfileMapper.ToDto(shop, history, today, displayNames);
    }
#pragma warning restore CA1062

    private Task<IReadOnlyDictionary<Guid, string>> LoadDisplayNamesAsync(
        Guid shopId,
        GstFilingProfileHistory history,
        CancellationToken ct)
    {
        if (history.Revisions.Count == 0)
        {
            return Task.FromResult<IReadOnlyDictionary<Guid, string>>(
                new Dictionary<Guid, string>());
        }

        var actorIds = history.Revisions
            .Select(revision => revision.DeclaredByUserId)
            .Distinct()
            .ToArray();
        return users.GetDisplayNamesAsync(shopId, actorIds, ct);
    }
}

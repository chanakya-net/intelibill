using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Auth.DTOs;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Shops.Queries.GetMyShops;

public sealed class GetMyShopsQueryHandler(IUserRepository userRepository, IShopRepository directory)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.Authentication)]
    public async Task<ErrorOr<IReadOnlyList<UserShopDto>>> HandleAsync(GetMyShopsQuery query, CancellationToken cancellationToken)
    {
        var user = await userRepository.GetByIdWithDetailsAsync(query.UserId, cancellationToken);
        if (user is null)
        {
            return Errors.Shop.UserNotFound;
        }

        var registrations = (await directory.ReadRegistrationsAsync(query.UserId, cancellationToken)).ToDictionary(row => row.ShopId);
        var shops = user.ShopMemberships
            .Where(sm => sm.Shop is not null)
            .OrderByDescending(sm => sm.IsDefault)
            .ThenByDescending(sm => sm.LastUsedAt)
            .Select(sm =>
            {
                var row = registrations.GetValueOrDefault(sm.ShopId);
                return new UserShopDto(sm.ShopId, sm.Shop.Name, sm.Role.ToString(), sm.IsDefault, sm.LastUsedAt,
                    sm.Shop.BusinessTimeZoneId, sm.Shop.City, row?.ShopReference, row?.RegistrationStatus);
            })
            .ToList();

        return shops;
    }
#pragma warning restore CA1062
}

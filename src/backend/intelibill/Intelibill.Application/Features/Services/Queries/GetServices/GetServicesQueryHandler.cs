using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Gst;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Services.DTOs;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Services.Queries.GetServices;

public sealed class GetServicesQueryHandler(
    IUserRepository userRepository,
    IServiceRepository serviceRepository,
    IShopRepository shopRepository,
    IGstFilingProfileReader gstFilingProfileReader,
    IBusinessClock businessClock)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<ServiceCatalogResultDto>> HandleAsync(
        GetServicesQuery query,
        CancellationToken cancellationToken)
    {
        var caller = await userRepository.GetByIdWithDetailsAsync(query.UserId, cancellationToken);
        if (caller is null)
        {
            return Errors.Auth.UserNotFound;
        }

        var callerMembership = caller.ShopMemberships.FirstOrDefault(sm => sm.ShopId == query.ActiveShopId);
        if (callerMembership is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (callerMembership.Role is not (ShopRole.Owner or ShopRole.Manager))
        {
            return Errors.Service.UserIsNotOwnerOrManager;
        }

        var shop = await shopRepository.GetByIdAsync(query.ActiveShopId, cancellationToken);
        var minimumHsnDigits = await GstGapRules.ResolveMinimumHsnDigitsAsync(
            shop,
            gstFilingProfileReader,
            businessClock,
            cancellationToken);

        var services = await serviceRepository.GetByShopIdAsync(
            query.ActiveShopId,
            query.IncludeInactive,
            query.Search,
            cancellationToken);

        var gstGaps = await ComputeGapsAsync(query, services, minimumHsnDigits, cancellationToken);
        var filtered = ApplyGapFilter(services, query.GstGap, minimumHsnDigits);

        return new ServiceCatalogResultDto(filtered.Select(ToDto).ToList(), gstGaps);
    }
#pragma warning restore CA1062

    private async Task<GstGapCounts> ComputeGapsAsync(
        GetServicesQuery query,
        IReadOnlyList<Service> loadedServices,
        int? minimumHsnDigits,
        CancellationToken cancellationToken)
    {
        if (minimumHsnDigits is not { } minDigits)
        {
            return GstGapCounts.Zero;
        }

        var shopServices = string.IsNullOrWhiteSpace(query.Search)
            ? loadedServices
            : await serviceRepository.GetByShopIdAsync(
                query.ActiveShopId,
                includeInactive: false,
                search: null,
                cancellationToken);

        var missingHsn = shopServices.Count(s => GstGapRules.HasMissingHsn(s.IsActive, s.SupplyClass, s.HsnCode));
        var shortHsn = shopServices.Count(s => GstGapRules.HasShortHsn(s.IsActive, s.SupplyClass, s.HsnCode, minDigits));
        var classRequired = shopServices.Count(s =>
            GstGapRules.HasClassRequired(s.IsActive, s.SupplyClass, s.TaxRatePercent == 0m));

        return new GstGapCounts(missingHsn, shortHsn, classRequired);
    }

    private static IEnumerable<Service> ApplyGapFilter(
        IReadOnlyList<Service> services,
        GstCatalogueGap? gap,
        int? minimumHsnDigits)
    {
        if (gap is null)
        {
            return services;
        }

        if (minimumHsnDigits is not { } minDigits)
        {
            return [];
        }

        return services.Where(s =>
            GstGapRules.Matches(gap.Value, s.IsActive, s.SupplyClass, s.HsnCode, s.TaxRatePercent == 0m, minDigits));
    }

    private static ServiceDto ToDto(Service service) =>
        new(
            service.Id,
            service.Code,
            service.Name,
            service.Description,
            service.Price,
            service.HsnCode,
            service.TaxRatePercent,
            service.TaxIncluded,
            service.IsActive,
            service.SupplyClass);
}

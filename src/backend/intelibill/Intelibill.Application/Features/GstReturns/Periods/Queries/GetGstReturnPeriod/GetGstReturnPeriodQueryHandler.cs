using ErrorOr;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.GstReturns.Periods.DTOs;
using Intelibill.Application.Features.GstReturns.Periods.Services;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.Policies;
using AppErrors = Intelibill.Application.Common.Errors.Errors;

namespace Intelibill.Application.Features.GstReturns.Periods.Queries.GetGstReturnPeriod;

/// <summary>Reads one GST return period with its immutable audit events. Owner or manager.</summary>
public sealed class GetGstReturnPeriodQueryHandler(
    IShopRepository shopRepository,
    IGstFilingProfileReader filingProfileReader,
    IGstReturnPeriodRepository gstReturnPeriodRepository)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<GstReturnPeriodDetailDto>> HandleAsync(
        GetGstReturnPeriodQuery query,
        CancellationToken cancellationToken)
    {
        var role = await shopRepository.GetActiveRoleAsync(query.ActorUserId, query.ShopId, cancellationToken);
        if (role is not (ShopRole.Owner or ShopRole.Manager))
        {
            return AppErrors.GstReturn.OwnerOrManagerRequired;
        }

        if (!Enum.IsDefined(query.ReturnType))
        {
            return AppErrors.GstReturn.ReturnTypeInvalid;
        }

        if (query.PeriodStart.Day != 1)
        {
            return AppErrors.GstReturn.PeriodInvalid;
        }

        var shop = await shopRepository.GetByIdAsync(query.ShopId, cancellationToken);
        if (shop is null)
        {
            return AppErrors.Shop.ShopNotFound;
        }

        var gstin = shop.TaxRegime == TaxRegime.Regular ? Gstin.Normalize(shop.GstNumber) : null;
        if (gstin is null || !Gstin.IsValid(gstin))
        {
            return AppErrors.GstReturn.NotApplicable;
        }

        var profile = await filingProfileReader.InForceOnAsync(query.ShopId, query.PeriodStart, cancellationToken);
        var frequency = profile?.FilingFrequency ?? GstFilingFrequency.Monthly;
        if (!GstReturnPeriodRules.IsApplicable(query.ReturnType, frequency, query.PeriodStart))
        {
            return AppErrors.GstReturn.NotApplicable;
        }

        var kind = GstReturnPeriodRules.PeriodKindFor(query.ReturnType, frequency);
        var periodEnd = GstReturnPeriodRules.PeriodEndOf(kind, query.PeriodStart);
        var spec = new GstReturnPeriodRules.ReturnPeriodSpec(query.ReturnType, kind, query.PeriodStart, periodEnd);

        var period = await gstReturnPeriodRepository.GetAsync(
            query.ShopId,
            gstin,
            query.ReturnType,
            query.PeriodStart,
            cancellationToken);
        IReadOnlyList<GstReturnPeriodEvent> events = period is null
            ? []
            : await gstReturnPeriodRepository.GetEventsAsync(query.ShopId, [period.Id], cancellationToken);

        var carriedForward = await GstReturnPeriodMapper.LoadCarriedForwardCountAsync(
            gstReturnPeriodRepository,
            query.ShopId,
            gstin,
            spec,
            cancellationToken);
        return GstReturnPeriodMapper.MapDetail(spec, gstin, period, events, carriedForward);
    }
#pragma warning restore CA1062
}

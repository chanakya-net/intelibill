using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.GstReturns.Periods.DTOs;
using Intelibill.Application.Features.GstReturns.Periods.Services;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;
using AppErrors = Intelibill.Application.Common.Errors.Errors;

namespace Intelibill.Application.Features.GstReturns.Periods.Queries.GetGstReturnPeriods;

/// <summary>
/// Lists all GST return periods applicable to the shop across an Indian fiscal year (April to March)
/// with status, filing details and carried-forward row counts. Owner or manager.
/// </summary>
public sealed class GetGstReturnPeriodsQueryHandler(
    IShopRepository shopRepository,
    IGstFilingProfileReader filingProfileReader,
    IGstReturnPeriodRepository gstReturnPeriodRepository,
    IBusinessClock businessClock)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<GstReturnPeriodsOverviewDto>> HandleAsync(
        GetGstReturnPeriodsQuery query,
        CancellationToken cancellationToken)
    {
        var role = await shopRepository.GetActiveRoleAsync(query.ActorUserId, query.ShopId, cancellationToken);
        if (role is not (ShopRole.Owner or ShopRole.Manager))
        {
            return AppErrors.GstReturn.OwnerOrManagerRequired;
        }

        var shop = await shopRepository.GetByIdAsync(query.ShopId, cancellationToken);
        if (shop is null)
        {
            return AppErrors.Shop.ShopNotFound;
        }

        var today = businessClock.Today(shop.BusinessTimeZoneId);
        var fiscalYear = query.FiscalYearStart == 0
            ? FiscalYear.ForBusinessDate(today).StartYear
            : query.FiscalYearStart;
        if (fiscalYear is < 2000 or > 2999)
        {
            return AppErrors.PostingPeriod.FiscalYearInvalid;
        }

        var gstin = Gstin.Normalize(shop.GstNumber);
        if (!GstReturnsEligibility.CanUse(shop))
        {
            return new GstReturnPeriodsOverviewDto(
                fiscalYear,
                Applicable: false,
                shop.TaxRegime,
                gstin,
                FilingFrequency: null,
                Periods: []);
        }

        return await BuildApplicableOverviewAsync(shop.Id, shop.TaxRegime, gstin!, fiscalYear, today, cancellationToken);
    }
#pragma warning restore CA1062

    private async Task<GstReturnPeriodsOverviewDto> BuildApplicableOverviewAsync(
        Guid shopId,
        TaxRegime taxRegime,
        string gstin,
        int fiscalYear,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        var history = await filingProfileReader.HistoryAsync(shopId, cancellationToken);
        GstFilingFrequency FrequencyOn(DateOnly date) =>
            history.InForceOn(date)?.FilingFrequency ?? GstFilingFrequency.Monthly;

        var fyStart = new DateOnly(fiscalYear, 4, 1);
        var fyEnd = fyStart.AddYears(1).AddDays(-1);
        var referenceDate = today < fyStart ? fyStart : today > fyEnd ? fyEnd : today;
        var summaryFrequency = FrequencyOn(referenceDate);

        var schedule = GstReturnPeriodRules.BuildFiscalYearSchedule(fiscalYear, FrequencyOn);
        var stored = await gstReturnPeriodRepository.GetForFiscalYearAsync(shopId, gstin, fiscalYear, cancellationToken);
        var byKey = stored.ToDictionary(p => (p.ReturnType, p.PeriodStart));
        var filedIffMonths = stored
            .Where(p => p.ReturnType == GstReturnType.Iff && p.Status == GstReturnStatus.Filed)
            .Select(p => GstReturnMonth.Of(p.PeriodStart).Value)
            .ToHashSet();

        var buckets = await gstReturnPeriodRepository.GetCarriedForwardCountsAsync(
            shopId,
            gstin,
            GstReturnMonth.Of(fyStart),
            GstReturnMonth.Of(fyEnd),
            cancellationToken);

        var summaries = schedule
            .Select(spec =>
            {
                byKey.TryGetValue((spec.ReturnType, spec.PeriodStart), out var existing);
                var carriedForward = GstReturnPeriodMapper.CountCarriedForwardForPeriod(spec, buckets, filedIffMonths);
                return GstReturnPeriodMapper.MapSummary(spec, existing, carriedForward);
            })
            .ToList();

        return new GstReturnPeriodsOverviewDto(
            fiscalYear,
            Applicable: true,
            taxRegime,
            gstin,
            summaryFrequency,
            summaries);
    }
}

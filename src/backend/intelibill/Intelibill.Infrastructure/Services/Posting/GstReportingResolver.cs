using Intelibill.Application.Common.Posting;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Policies;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.Posting;

/// <summary>
/// Pure-walk and read-only helper for <see cref="PostingPeriodPolicy"/>: resolves a shop's GSTIN,
/// filing-frequency history and the carry-forward target months for a business month. Holds no locks
/// and never controls transactions.
/// </summary>
internal sealed class GstReportingResolver(
    ApplicationDbContext context,
    IGstFilingProfileReader filingProfileReader)
{
    internal sealed record ShopGstContext(string Gstin, GstFilingProfileHistory History);

    internal sealed record FiledReturnPeriodSummary(
        GstReturnType ReturnType,
        DateOnly PeriodStart,
        DateOnly PeriodEnd);

    internal sealed record FiledGstr3bPeriod(string Gstin, DateOnly Start, DateOnly End);

    public Task<string?> ReadShopGstinAsync(Guid shopId, CancellationToken ct) =>
        context.Shops.Where(shop => shop.Id == shopId).Select(shop => shop.GstNumber).SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyList<FiledGstr3bPeriod>> ReadFiledGstr3bAsync(
        Guid shopId, string[] gstins, DateOnly fromMonthStart, CancellationToken ct) =>
        gstins.Length == 0 ? [] : await context.GstReturnPeriods.AsNoTracking()
            .Where(period => period.ShopId == shopId
                && gstins.Contains(period.Gstin)
                && period.ReturnType == GstReturnType.Gstr3b
                && period.Status == GstReturnStatus.Filed
                && period.PeriodEnd >= fromMonthStart)
            .OrderBy(period => period.PeriodStart)
            .Select(period => new FiledGstr3bPeriod(period.Gstin, period.PeriodStart, period.PeriodEnd))
            .ToListAsync(ct);

    public async Task<ShopGstContext?> ReadShopGstContextAsync(
        Guid shopId,
        CancellationToken cancellationToken)
    {
        var shop = await context.Shops
            .AsNoTracking()
            .Where(s => s.Id == shopId)
            .Select(s => new { s.TaxRegime, s.GstNumber })
            .FirstOrDefaultAsync(cancellationToken);

        if (shop is null || shop.TaxRegime != TaxRegime.Regular)
        {
            return null;
        }

        var gstin = Gstin.Normalize(shop.GstNumber);
        if (gstin is null || !Gstin.IsValid(gstin))
        {
            return null;
        }

        var history = await filingProfileReader.HistoryAsync(shopId, cancellationToken);
        return new ShopGstContext(gstin, history);
    }

    public async Task<IReadOnlyList<FiledReturnPeriodSummary>> ReadFiledPeriodsUntrackedAsync(
        Guid shopId,
        string gstin,
        DateOnly fromMonthStart,
        CancellationToken cancellationToken) =>
        await context.GstReturnPeriods
            .AsNoTracking()
            .Where(p => p.ShopId == shopId
                && p.Gstin == gstin
                && p.Status == GstReturnStatus.Filed
                && p.PeriodEnd >= fromMonthStart)
            .OrderBy(p => p.PeriodStart)
            .ThenBy(p => p.ReturnType)
            .Select(p => new FiledReturnPeriodSummary(p.ReturnType, p.PeriodStart, p.PeriodEnd))
            .ToListAsync(cancellationToken);

    public static GstReporting ResolveReporting(
        DateOnly monthStart,
        GstFilingProfileHistory history,
        IReadOnlyList<FiledReturnPeriodSummary> filedPeriods)
    {
        if (filedPeriods.Count == 0)
        {
            return GstReporting.Natural(monthStart);
        }

        var filedSet = filedPeriods
            .Select(p => (p.ReturnType, p.PeriodStart))
            .ToHashSet();

        GstFilingFrequency FrequencyOn(DateOnly date) =>
            history.InForceOn(date)?.FilingFrequency ?? GstFilingFrequency.Monthly;

        bool IsFiled(GstReturnType type, DateOnly start) =>
            filedSet.Contains((type, start));

        var registered = GstReturnPeriodRules.ResolveReturnMonth(
            monthStart,
            BuyerScope.Registered,
            FrequencyOn,
            IsFiled);
        var other = GstReturnPeriodRules.ResolveReturnMonth(
            monthStart,
            BuyerScope.Other,
            FrequencyOn,
            IsFiled);

        return new GstReporting(registered.Value, other.Value);
    }

    public static bool IsCoveredByFiledReturn(
        DateOnly monthStart,
        BuyerScope scope,
        GstFilingProfileHistory history,
        IReadOnlyList<GstReturnPeriod> filedCovering)
    {
        if (filedCovering.Count == 0)
        {
            return false;
        }

        var frequency = history.InForceOn(monthStart)?.FilingFrequency ?? GstFilingFrequency.Monthly;
        var filedSet = filedCovering
            .Select(p => (p.ReturnType, p.PeriodStart))
            .ToHashSet();

        return GstReturnPeriodRules.IsCoveredByFiledOutwardReturn(
            frequency,
            monthStart,
            scope,
            (type, start) => filedSet.Contains((type, start)));
    }
}

using System.Globalization;
using Intelibill.Application.Features.GstReturns.Periods.DTOs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Periods.Services;

internal static class GstReturnPeriodMapper
{
    public static string FormatPeriod(DateOnly periodStart) =>
        periodStart.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    public static GstReturnPeriodSummaryDto MapSummary(
        GstReturnPeriodRules.ReturnPeriodSpec spec,
        GstReturnPeriod? period,
        int carriedForwardCount) =>
        new(
            spec.ReturnType,
            spec.PeriodKind,
            FormatPeriod(spec.PeriodStart),
            spec.PeriodStart,
            spec.PeriodEnd,
            period?.Status ?? GstReturnStatus.Open,
            period?.PreparedAt,
            period?.PreparedHash,
            period?.FiledAt,
            period?.FiledOn,
            period?.Arn,
            period?.FiledHash,
            carriedForwardCount);

    public static GstReturnPeriodDetailDto MapDetail(
        GstReturnPeriodRules.ReturnPeriodSpec spec,
        string gstin,
        GstReturnPeriod? period,
        IReadOnlyList<GstReturnPeriodEvent> events,
        int carriedForwardCount) =>
        new(
            spec.ReturnType,
            spec.PeriodKind,
            FormatPeriod(spec.PeriodStart),
            spec.PeriodStart,
            spec.PeriodEnd,
            period?.Status ?? GstReturnStatus.Open,
            period?.PreparedAt,
            period?.PreparedHash,
            period?.FiledAt,
            period?.FiledOn,
            period?.Arn,
            period?.FiledHash,
            carriedForwardCount,
            gstin,
            events.Select(MapEvent).ToList());

    public static GstReturnPeriodDetailDto MapDetail(
        GstReturnPeriod period,
        IReadOnlyList<GstReturnPeriodEvent> events,
        int carriedForwardCount) =>
        new(
            period.ReturnType,
            period.PeriodKind,
            FormatPeriod(period.PeriodStart),
            period.PeriodStart,
            period.PeriodEnd,
            period.Status,
            period.PreparedAt,
            period.PreparedHash,
            period.FiledAt,
            period.FiledOn,
            period.Arn,
            period.FiledHash,
            carriedForwardCount,
            period.Gstin,
            events.Select(MapEvent).ToList());

    public static async Task<int> LoadCarriedForwardCountAsync(
        IGstReturnPeriodRepository repository,
        Guid shopId,
        string gstin,
        GstReturnPeriodRules.ReturnPeriodSpec spec,
        CancellationToken cancellationToken)
    {
        var buckets = await repository.GetCarriedForwardCountsAsync(
            shopId,
            gstin,
            GstReturnMonth.Of(spec.PeriodStart),
            GstReturnMonth.Of(spec.PeriodEnd),
            cancellationToken);

        var filedIffMonths = new HashSet<int>();
        if (spec.ReturnType == GstReturnType.Gstr1 && spec.PeriodKind == GstPeriodKind.Quarter)
        {
            var fy = FiscalYear.ForBusinessDate(spec.PeriodStart).StartYear;
            var fyPeriods = await repository.GetForFiscalYearAsync(shopId, gstin, fy, cancellationToken);
            foreach (var row in fyPeriods)
            {
                if (row.ReturnType == GstReturnType.Iff && row.Status == GstReturnStatus.Filed)
                {
                    filedIffMonths.Add(GstReturnMonth.Of(row.PeriodStart).Value);
                }
            }
        }

        return CountCarriedForwardForPeriod(spec, buckets, filedIffMonths);
    }

    public static int CountCarriedForwardForPeriod(
        GstReturnPeriodRules.ReturnPeriodSpec spec,
        IReadOnlyList<CarriedForwardBucket> buckets,
        IReadOnlySet<int> filedIffMonths)
    {
        if (buckets.Count == 0)
        {
            return 0;
        }

        var coveredMonths = GstReturnPeriodRules
            .CoveredMonths(spec.PeriodKind, spec.PeriodStart)
            .Select(GstReturnMonth.Of)
            .Select(m => m.Value)
            .ToHashSet();

        var total = 0;
        foreach (var bucket in buckets)
        {
            if (!coveredMonths.Contains(bucket.ReturnPeriod))
            {
                continue;
            }

            if (spec.ReturnType == GstReturnType.Iff && !bucket.BuyerIsRegistered)
            {
                continue;
            }

            if (spec.ReturnType == GstReturnType.Gstr1
                && spec.PeriodKind == GstPeriodKind.Quarter
                && bucket.BuyerIsRegistered
                && filedIffMonths.Contains(bucket.ReturnPeriod))
            {
                continue;
            }

            total += bucket.RowCount;
        }

        return total;
    }

    private static GstReturnPeriodEventDto MapEvent(GstReturnPeriodEvent periodEvent) =>
        new(
            periodEvent.Id,
            periodEvent.Action,
            periodEvent.Hash,
            periodEvent.Arn,
            periodEvent.Reason,
            periodEvent.ActorUserId,
            periodEvent.OccurredAt);
}

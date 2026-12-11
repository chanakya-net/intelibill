using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Sales.Services;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.Exports;

internal sealed class TallySourceBudget(int remaining)
{
    public int Used { get; private set; }

    internal async Task<ErrorOr<List<T>>> ReadAsync<T>(IQueryable<T> query, CancellationToken ct)
    {
        var rows = await query.Take(Math.Max(0, remaining - Used) + 1).ToListAsync(ct);
        if (rows.Count > remaining - Used)
        {
            var count = ExportReadLimits.SourceRows - remaining + Used + rows.Count;
            return Errors.Export.ReadLimitExceeded(ExportReadLimits.SourceRows, count, "tally", "tallyXml");
        }

        Used += rows.Count;
        return rows;
    }
}

internal static class TallyBusinessDates
{
    internal static DateTimeOffset StartUtc(DateOnly businessDate, TimeZoneInfo zone)
    {
        var local = businessDate.ToDateTime(TimeOnly.MinValue);
        // Some zones skip midnight at a clock change. Start at the first valid local minute.
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        var utc = zone.IsAmbiguousTime(local)
            ? new DateTimeOffset(local, zone.GetAmbiguousTimeOffsets(local).Max()).ToUniversalTime()
            : new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
        return utc;
    }

    internal static DateTimeOffset EndUtc(DateOnly businessDate, TimeZoneInfo zone) =>
        businessDate == DateOnly.MaxValue ? DateTimeOffset.MaxValue : StartUtc(businessDate.AddDays(1), zone);
}

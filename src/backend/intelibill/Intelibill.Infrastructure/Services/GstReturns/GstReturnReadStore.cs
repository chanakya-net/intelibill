using System.Data;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.GstReturns.Gstr1.Services;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Intelibill.Infrastructure.Services.GstReturns;

/// <summary>
/// Read-only repeatable-read snapshot store for GSTR-1 / IFF report generation, with a passthrough mode
/// (<see cref="UseCurrentTransaction"/>) for computing figures inside an existing prepare/file transaction.
/// </summary>
public sealed class GstReturnReadStore(ApplicationDbContext context) : IGstReturnReadStore
{
    public async Task<IGstReturnReadSnapshot> OpenSnapshotAsync(CancellationToken cancellationToken)
    {
        if (context.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null)
        {
            throw new InvalidOperationException(
                "GSTR-1 exports require their own read-only repeatable-read transaction.");
        }

        var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);
        try
        {
            await context.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
            return new GstReturnReadSnapshot(context, transaction);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public IGstReturnReadSnapshot UseCurrentTransaction() =>
        new GstReturnReadSnapshot(context, ownedTransaction: null);
}

internal sealed partial class GstReturnReadSnapshot(
    ApplicationDbContext db,
    IDbContextTransaction? ownedTransaction) : IGstReturnReadSnapshot
{
    public ValueTask DisposeAsync() =>
        ownedTransaction is not null ? ownedTransaction.DisposeAsync() : ValueTask.CompletedTask;

    public async Task<long> CountOutwardRowsAsync(
        Guid shopId,
        IReadOnlyList<int> returnPeriods,
        CancellationToken cancellationToken)
    {
        var periods = returnPeriods.ToArray();
        return await db.GstOutwardLines
            .AsNoTracking()
            .Where(l => l.ShopId == shopId && periods.Contains(l.ReturnPeriod))
            .LongCountAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Gstr1OutwardRow>> ReadOutwardRowsPageAsync(
        Guid shopId,
        IReadOnlyList<int> returnPeriods,
        Gstr1OutwardCursor? cursor,
        int pageSize,
        CancellationToken cancellationToken)
    {
        if (pageSize is < 1 or > ExportReadLimits.PageSize)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize));
        }

        var periods = returnPeriods.ToArray();
        var query = db.GstOutwardLines
            .AsNoTracking()
            .Where(l => l.ShopId == shopId && periods.Contains(l.ReturnPeriod));

        if (cursor is not null)
        {
            var lastPeriod = cursor.ReturnPeriod;
            var lastId = cursor.LastId;
            query = query.Where(l =>
                l.ReturnPeriod > lastPeriod
                || (l.ReturnPeriod == lastPeriod && l.Id.CompareTo(lastId) > 0));
        }

        return await query
            .OrderBy(l => l.ReturnPeriod)
            .ThenBy(l => l.Id)
            .Take(pageSize)
            .Select(l => new Gstr1OutwardRow(
                l.Id,
                l.Gstin,
                l.DocKind,
                l.EntryKind,
                l.ReversesLineId,
                l.DocType,
                l.DocSeries,
                l.DocNumber,
                l.DocDate,
                l.ReturnPeriod,
                l.FiscalYearStart,
                l.SaleId,
                l.SaleReturnId,
                l.OriginalDocNumber,
                l.OriginalDocDate,
                l.BuyerGstin,
                l.BuyerStateCode,
                l.BuyerRegType,
                l.PlaceOfSupply,
                l.IsInterstate,
                l.ReverseCharge,
                l.LineNumber,
                l.SupplyClass,
                l.NeedsClassReview,
                l.HsnSac,
                l.Uqc,
                l.Quantity,
                l.RatePercent,
                l.TaxableValue,
                l.Igst,
                l.Cgst,
                l.SgstUtgst,
                l.Cess,
                l.IsUnionTerritoryTax,
                l.InvoiceValue))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Gstr1ExpiredLeaseFact>> ReadExpiredLeasesAsync(
        Guid shopId,
        DateOnly periodStart,
        DateOnly periodEnd,
        CancellationToken cancellationToken)
    {
        var startUtc = new DateTimeOffset(periodStart.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var endUtcExclusive = new DateTimeOffset(
            periodEnd.AddDays(1).ToDateTime(TimeOnly.MinValue),
            TimeSpan.Zero);

        var leases = await db.InvoiceLeases
            .AsNoTracking()
            .Where(l => l.ShopId == shopId
                && l.ExpiresAt >= startUtc
                && l.ExpiresAt < endUtcExclusive)
            .OrderBy(l => l.FiscalYearStart)
            .ThenBy(l => l.Prefix)
            .ThenBy(l => l.RangeStart)
            .Take(ExportReadLimits.PageSize)
            .Select(l => new
            {
                Series = l.InvoiceSequence.SeriesCode,
                l.Prefix,
                l.FiscalYearStart,
                l.NumberPadding,
                l.RangeStart,
                l.RangeEnd,
                l.NextNumber,
            })
            .ToListAsync(cancellationToken);

        return leases
            .Select(l =>
            {
                var rangeSize = Math.Max(0, l.RangeEnd - l.RangeStart + 1);
                var used = Math.Clamp(l.NextNumber - l.RangeStart, 0, rangeSize);
                return new Gstr1ExpiredLeaseFact(
                    l.Series,
                    l.Prefix,
                    l.FiscalYearStart,
                    l.NumberPadding,
                    l.RangeStart,
                    l.RangeEnd,
                    used);
            })
            .ToArray();
    }
}

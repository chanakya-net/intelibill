using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.GstReturns.Gstr1.Services;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.GstReturns;

internal sealed partial class GstReturnReadSnapshot
{
    private const int SampleLimit = 5;

    public async Task<Gstr1ChecklistFacts> ReadChecklistFactsAsync(
        GstReturnPeriodKey key,
        GstFilingFrequency filingFrequency,
        IReadOnlyList<Gstr1OutwardRow> rows,
        CancellationToken cancellationToken)
    {
        var (snapshotlessCount, snapshotlessSamples) = await ReadSnapshotlessSalesAsync(
            key.ShopId, key.PeriodStart, key.PeriodEnd, cancellationToken);
        var (unprojectedCount, unprojectedSamples) = await ReadUnprojectedSalesAsync(
            key.ShopId, key.PeriodStart, key.PeriodEnd, cancellationToken);
        var (refusedCount, refusedSamples) = await ReadRefusedSupplyIssuesAsync(
            key.ShopId, key.PeriodStart, key.PeriodEnd, cancellationToken);
        var previousUnfiled = await IsPreviousPeriodUnfiledAsync(key, filingFrequency, cancellationToken);
        var filedIffMonths = await ReadFiledIffMonthsAsync(key, cancellationToken);
        var originalInvoices = await ReadOriginalInvoicesForUnregisteredCreditNotesAsync(
            key.ShopId, rows, cancellationToken);
        var (saleCustomers, returnCustomers) = await ReadCustomerNamesAsync(key.ShopId, rows, cancellationToken);

        return new Gstr1ChecklistFacts(
            snapshotlessCount,
            snapshotlessSamples,
            unprojectedCount,
            unprojectedSamples,
            refusedCount,
            refusedSamples,
            previousUnfiled,
            filedIffMonths,
            originalInvoices,
            saleCustomers,
            returnCustomers);
    }

    internal async Task<(int Count, IReadOnlyList<string> Samples)> ReadSnapshotlessSalesAsync(
        Guid shopId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken ct)
    {
        // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
        var count = await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value"
            FROM public.sales s
            INNER JOIN public.shops sh ON sh.id = s.shop_id
            LEFT JOIN LATERAL (
                SELECT il.seller_profile->'seller'->>'taxRegime' AS tax_regime
                FROM public.offline_submissions os
                INNER JOIN public.invoice_leases il ON il.id = os.original_lease_id
                WHERE os.shop_id = s.shop_id
                  AND os.sale_id = s.id
                  AND il.seller_profile IS NOT NULL
                ORDER BY os.received_at DESC
                LIMIT 1
            ) lease_profile ON TRUE
            WHERE s.shop_id = {shopId}
              AND s.status = 0
              AND s.business_date >= {fromDate}
              AND s.business_date <= {toDate}
              AND s.invoice_document IS NULL
              AND (
                  (lease_profile.tax_regime IS NOT NULL AND lease_profile.tax_regime IN ('Regular', 'Composition'))
                  OR (lease_profile.tax_regime IS NULL AND sh.tax_regime IN (1, 2))
              )
            """).SingleAsync(ct);

        if (count == 0)
        {
            return (0, []);
        }

        // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
        var samples = await db.Database.SqlQuery<string>($"""
            SELECT s.invoice_number AS "Value"
            FROM public.sales s
            INNER JOIN public.shops sh ON sh.id = s.shop_id
            LEFT JOIN LATERAL (
                SELECT il.seller_profile->'seller'->>'taxRegime' AS tax_regime
                FROM public.offline_submissions os
                INNER JOIN public.invoice_leases il ON il.id = os.original_lease_id
                WHERE os.shop_id = s.shop_id
                  AND os.sale_id = s.id
                  AND il.seller_profile IS NOT NULL
                ORDER BY os.received_at DESC
                LIMIT 1
            ) lease_profile ON TRUE
            WHERE s.shop_id = {shopId}
              AND s.status = 0
              AND s.business_date >= {fromDate}
              AND s.business_date <= {toDate}
              AND s.invoice_document IS NULL
              AND (
                  (lease_profile.tax_regime IS NOT NULL AND lease_profile.tax_regime IN ('Regular', 'Composition'))
                  OR (lease_profile.tax_regime IS NULL AND sh.tax_regime IN (1, 2))
              )
            ORDER BY s.business_date, s.invoice_number
            LIMIT {SampleLimit}
            """).ToListAsync(ct);

        return (count, samples);
    }

    internal async Task<(int Count, IReadOnlyList<string> Samples)> ReadUnprojectedSalesAsync(
        Guid shopId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken ct)
    {
        // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
        var count = await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value"
            FROM public.sales s
            WHERE s.shop_id = {shopId}
              AND s.status = 0
              AND s.business_date >= {fromDate}
              AND s.business_date <= {toDate}
              AND s.invoice_document IS NOT NULL
              AND s.invoice_document->'seller'->>'taxRegime' IN ('Regular', 'Composition')
              AND nullif(btrim(s.invoice_document->'seller'->>'gstin'), '') IS NOT NULL
              AND NOT EXISTS (
                  SELECT 1
                  FROM public.gst_outward_lines g
                  WHERE g.shop_id = s.shop_id
                    AND g.sale_id = s.id
              )
            """).SingleAsync(ct);

        if (count == 0)
        {
            return (0, []);
        }

        // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
        var samples = await db.Database.SqlQuery<string>($"""
            SELECT s.invoice_number AS "Value"
            FROM public.sales s
            WHERE s.shop_id = {shopId}
              AND s.status = 0
              AND s.business_date >= {fromDate}
              AND s.business_date <= {toDate}
              AND s.invoice_document IS NOT NULL
              AND s.invoice_document->'seller'->>'taxRegime' IN ('Regular', 'Composition')
              AND nullif(btrim(s.invoice_document->'seller'->>'gstin'), '') IS NOT NULL
              AND NOT EXISTS (
                  SELECT 1
                  FROM public.gst_outward_lines g
                  WHERE g.shop_id = s.shop_id
                    AND g.sale_id = s.id
              )
            ORDER BY s.business_date, s.invoice_number
            LIMIT {SampleLimit}
            """).ToListAsync(ct);

        return (count, samples);
    }

    private async Task<(int Count, IReadOnlyList<string> Samples)> ReadRefusedSupplyIssuesAsync(
        Guid shopId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken ct)
    {
        // The period's dates are business (IST) days, so the window runs from IST midnight to IST midnight.
        var startUtc = BusinessCalendar.StartOf(fromDate);
        var endUtcExclusive = BusinessCalendar.StartOf(toDate.AddDays(1));

        var query = db.ReconciliationIssues
            .AsNoTracking()
            .Where(i => i.ShopId == shopId
                && i.IssueType == ReconciliationIssueType.DocumentReview
                && !i.IsResolved
                && i.CreatedAt >= startUtc
                && i.CreatedAt < endUtcExclusive);

        var count = await query.CountAsync(ct);
        if (count == 0)
        {
            return (0, []);
        }

        var samples = await query
            .OrderBy(i => i.CreatedAt)
            .Take(SampleLimit)
            .Select(i => i.InvoiceNumber ?? i.ClientSaleId)
            .ToListAsync(ct);

        return (count, samples);
    }

    private async Task<bool> IsPreviousPeriodUnfiledAsync(
        GstReturnPeriodKey key,
        GstFilingFrequency filingFrequency,
        CancellationToken ct)
    {
        var previousStart = key.PeriodKind == GstPeriodKind.Quarter
            ? key.PeriodStart.AddMonths(-3)
            : key.PeriodStart.AddMonths(-1);

        if (key.ReturnType == GstReturnType.Iff
            && !GstReturnPeriodRules.IsApplicable(GstReturnType.Iff, filingFrequency, previousStart))
        {
            return false;
        }

        var previousMonths = GstReturnPeriodRules
            .CoveredMonths(key.PeriodKind, previousStart)
            .Select(m => GstReturnMonth.Of(m).Value)
            .ToArray();

        var hadActivity = await db.GstOutwardLines
            .AsNoTracking()
            .AnyAsync(l => l.ShopId == key.ShopId
                && l.Gstin == key.Gstin
                && previousMonths.Contains(l.ReturnPeriod), ct);

        if (!hadActivity)
        {
            return false;
        }

        var isFiled = await db.GstReturnPeriods
            .AsNoTracking()
            .AnyAsync(p => p.ShopId == key.ShopId
                && p.Gstin == key.Gstin
                && p.ReturnType == key.ReturnType
                && p.PeriodStart == previousStart
                && p.Status == GstReturnStatus.Filed, ct);

        return !isFiled;
    }

    private async Task<IReadOnlySet<int>> ReadFiledIffMonthsAsync(
        GstReturnPeriodKey key,
        CancellationToken ct)
    {
        if (key.ReturnType != GstReturnType.Gstr1 || key.PeriodKind != GstPeriodKind.Quarter)
        {
            return new HashSet<int>();
        }

        var iffMonths = new[] { key.PeriodStart, key.PeriodStart.AddMonths(1) };
        var filedStarts = await db.GstReturnPeriods
            .AsNoTracking()
            .Where(p => p.ShopId == key.ShopId
                && p.Gstin == key.Gstin
                && p.ReturnType == GstReturnType.Iff
                && p.Status == GstReturnStatus.Filed
                && iffMonths.Contains(p.PeriodStart))
            .Select(p => p.PeriodStart)
            .ToListAsync(ct);

        return filedStarts.Select(m => GstReturnMonth.Of(m).Value).ToHashSet();
    }

    private async Task<IReadOnlyDictionary<string, Gstr1OriginalInvoiceInfo>>
        ReadOriginalInvoicesForUnregisteredCreditNotesAsync(
            Guid shopId,
            IReadOnlyList<Gstr1OutwardRow> rows,
            CancellationToken ct)
    {
        var numbers = rows
            .Where(r => r.DocKind == GstDocumentKind.CreditNote
                && string.IsNullOrWhiteSpace(r.BuyerGstin)
                && r.IsInterstate
                && !string.IsNullOrWhiteSpace(r.OriginalDocNumber))
            .Select(r => r.OriginalDocNumber!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (numbers.Length == 0)
        {
            return new Dictionary<string, Gstr1OriginalInvoiceInfo>(StringComparer.Ordinal);
        }

        var map = new Dictionary<string, Gstr1OriginalInvoiceInfo>(StringComparer.Ordinal);
        foreach (var batch in numbers.Chunk(ExportReadLimits.PageSize))
        {
            var found = await db.GstOutwardLines
                .AsNoTracking()
                .Where(l => l.ShopId == shopId
                    && l.DocKind == GstDocumentKind.Invoice
                    && l.EntryKind == GstLedgerEntryKind.Original
                    && batch.Contains(l.DocNumber))
                .Select(l => new { l.DocNumber, l.InvoiceValue, l.DocDate, l.IsInterstate })
                .Distinct()
                .OrderBy(l => l.DocNumber)
                .Take(ExportReadLimits.PageSize)
                .ToListAsync(ct);

            foreach (var item in found)
            {
                map.TryAdd(item.DocNumber, new Gstr1OriginalInvoiceInfo(
                    Math.Abs(item.InvoiceValue),
                    item.DocDate,
                    item.IsInterstate));
            }
        }

        return map;
    }

    private async Task<(IReadOnlyDictionary<Guid, string> Sales, IReadOnlyDictionary<Guid, string> Returns)>
        ReadCustomerNamesAsync(
            Guid shopId,
            IReadOnlyList<Gstr1OutwardRow> rows,
            CancellationToken ct)
    {
        var saleIds = rows
            .Where(r => !string.IsNullOrWhiteSpace(r.BuyerGstin) && r.SaleId.HasValue)
            .Select(r => r.SaleId!.Value)
            .Distinct()
            .ToArray();
        var returnIds = rows
            .Where(r => !string.IsNullOrWhiteSpace(r.BuyerGstin) && r.SaleReturnId.HasValue)
            .Select(r => r.SaleReturnId!.Value)
            .Distinct()
            .ToArray();

        var saleNames = new Dictionary<Guid, string>();
        foreach (var batch in saleIds.Chunk(ExportReadLimits.PageSize))
        {
            var found = await db.Sales
                .AsNoTracking()
                .Where(s => s.ShopId == shopId && batch.Contains(s.Id) && s.CustomerName != null)
                .OrderBy(s => s.Id)
                .Select(s => new { s.Id, s.CustomerName })
                .Take(ExportReadLimits.PageSize)
                .ToListAsync(ct);
            foreach (var item in found)
            {
                if (!string.IsNullOrWhiteSpace(item.CustomerName))
                {
                    saleNames[item.Id] = item.CustomerName;
                }
            }
        }

        var returnNames = new Dictionary<Guid, string>();
        foreach (var batch in returnIds.Chunk(ExportReadLimits.PageSize))
        {
            var found = await db.SaleReturns
                .AsNoTracking()
                .Where(r => r.ShopId == shopId && batch.Contains(r.Id))
                .Join(
                    db.Sales.AsNoTracking().Where(s => s.ShopId == shopId && s.CustomerName != null),
                    r => r.SaleId,
                    s => s.Id,
                    (r, s) => new { r.Id, s.CustomerName })
                .OrderBy(x => x.Id)
                .Take(ExportReadLimits.PageSize)
                .ToListAsync(ct);
            foreach (var item in found)
            {
                if (!string.IsNullOrWhiteSpace(item.CustomerName))
                {
                    returnNames[item.Id] = item.CustomerName!;
                }
            }
        }

        return (saleNames, returnNames);
    }
}

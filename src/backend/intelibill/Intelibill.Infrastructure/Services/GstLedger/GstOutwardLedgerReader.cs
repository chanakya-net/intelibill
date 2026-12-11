using Intelibill.Application.Features.GstLedger;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.GstLedger;

internal sealed class GstOutwardLedgerReader(ApplicationDbContext context) : IGstOutwardLedgerReader
{
    public async Task<GstOutwardLedgerGaps> ReadGapsAsync(
        Guid shopId,
        GstReturnMonth fromMonth,
        GstReturnMonth toMonth,
        CancellationToken cancellationToken = default)
    {
        var fromDate = fromMonth.FirstDay;
        var toDate = toMonth.LastDay;

        var undocumentedRows = await ReadUndocumentedSalesAsync(shopId, fromDate, toDate, cancellationToken);
        var unprojectedCount = await CountUnprojectedSalesAsync(shopId, fromDate, toDate, cancellationToken);

        var undocumented = undocumentedRows
            .Select(row => new UndocumentedSale(
                row.SaleId,
                row.InvoiceNumber,
                row.BusinessDate,
                row.Total,
                (SaleSource)row.Source,
                row.ReviewIssueId,
                row.ReasonCode))
            .ToArray();

        return new GstOutwardLedgerGaps(undocumented, unprojectedCount);
    }

    // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
    private Task<List<UndocumentedSaleRow>> ReadUndocumentedSalesAsync(
        Guid shopId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken) =>
        context.Database.SqlQuery<UndocumentedSaleRow>($"""
            SELECT
                s.id AS sale_id,
                s.invoice_number,
                s.business_date,
                s.total_amount AS total,
                s.source,
                issue.id AS review_issue_id,
                issue.code AS reason_code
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
            LEFT JOIN LATERAL (
                SELECT ri.id, ri.code
                FROM public.reconciliation_issues ri
                WHERE ri.shop_id = s.shop_id
                  AND ri.issue_type = 11
                  AND NOT ri.is_resolved
                  AND s.client_sale_id IS NOT NULL
                  AND s.device_id IS NOT NULL
                  AND ri.client_sale_id = s.client_sale_id
                  AND ri.device_id = s.device_id
                ORDER BY ri.created_at DESC
                LIMIT 1
            ) issue ON TRUE
            WHERE s.shop_id = {shopId}
              AND s.status = 0
              AND s.business_date >= {fromDate}
              AND s.business_date <= {toDate}
              AND s.invoice_document IS NULL
              AND (
                  (lease_profile.tax_regime IS NOT NULL AND lease_profile.tax_regime IN ('Regular', 'Composition'))
                  OR (lease_profile.tax_regime IS NULL AND sh.tax_regime IN (1, 2))
              )
            ORDER BY s.business_date, s.invoice_number, s.id
            """).ToListAsync(cancellationToken);

    // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
    private Task<int> CountUnprojectedSalesAsync(
        Guid shopId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken) =>
        context.Database.SqlQuery<int>($"""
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
            """).SingleAsync(cancellationToken);

    private sealed record UndocumentedSaleRow(
        Guid SaleId,
        string InvoiceNumber,
        DateOnly BusinessDate,
        decimal Total,
        int Source,
        Guid? ReviewIssueId,
        string? ReasonCode);
}

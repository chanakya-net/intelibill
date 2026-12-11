using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Repositories;

internal sealed class GstOutwardLineRepository(ApplicationDbContext context) : IGstOutwardLineRepository
{
    public async Task<IReadOnlyList<Guid>> ListUnprojectedSaleIdsAsync(
        Guid shopId,
        Guid? afterSaleId,
        int take,
        CancellationToken cancellationToken = default)
    {
        if (take <= 0)
        {
            return [];
        }

        if (afterSaleId is { } cursor)
        {
            // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and
            // digest semantics.
            return await context.Database.SqlQuery<Guid>($"""
                SELECT s.id AS "Value"
                FROM public.sales s
                WHERE s.shop_id = {shopId}
                  AND s.status = 0
                  AND s.invoice_document IS NOT NULL
                  AND s.invoice_document->'seller'->>'taxRegime' IN ('Regular', 'Composition')
                  AND nullif(btrim(s.invoice_document->'seller'->>'gstin'), '') IS NOT NULL
                  AND s.id > {cursor}
                  AND NOT EXISTS (
                      SELECT 1
                      FROM public.gst_outward_lines g
                      WHERE g.shop_id = s.shop_id
                        AND g.sale_id = s.id
                  )
                ORDER BY s.id
                LIMIT {take}
                """).ToListAsync(cancellationToken);
        }

        // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
        return await context.Database.SqlQuery<Guid>($"""
            SELECT s.id AS "Value"
            FROM public.sales s
            WHERE s.shop_id = {shopId}
              AND s.status = 0
              AND s.invoice_document IS NOT NULL
              AND s.invoice_document->'seller'->>'taxRegime' IN ('Regular', 'Composition')
              AND nullif(btrim(s.invoice_document->'seller'->>'gstin'), '') IS NOT NULL
              AND NOT EXISTS (
                  SELECT 1
                  FROM public.gst_outward_lines g
                  WHERE g.shop_id = s.shop_id
                    AND g.sale_id = s.id
              )
            ORDER BY s.id
            LIMIT {take}
            """).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<UnprojectedSaleSnapshot>> GetSaleSnapshotsAsync(
        Guid shopId,
        IReadOnlyCollection<Guid> saleIds,
        CancellationToken cancellationToken = default)
    {
        if (saleIds.Count == 0)
        {
            return [];
        }

        var rows = await context.Sales
            .AsNoTracking()
            .Where(sale => sale.ShopId == shopId && saleIds.Contains(sale.Id) && sale.InvoiceDocument != null)
            .OrderBy(sale => sale.Id)
            .Select(sale => new { sale.Id, sale.InvoiceDocument })
            .ToListAsync(cancellationToken);

        return rows
            .Select(row => new UnprojectedSaleSnapshot(row.Id, row.InvoiceDocument!))
            .ToArray();
    }

    public void AddRange(IEnumerable<GstOutwardLine> lines) =>
        context.GstOutwardLines.AddRange(lines);
}

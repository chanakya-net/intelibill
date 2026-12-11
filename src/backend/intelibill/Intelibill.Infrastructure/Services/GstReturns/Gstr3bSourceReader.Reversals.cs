using Intelibill.Application.Features.GstReturns.Gstr3b;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.GstReturns;

internal sealed partial class Gstr3bSourceReader
{
    /// <summary>
    /// Credit to give back for bills voided after a filed GSTR-3B claimed them. A void books its reversal rows in one
    /// reporting month only, so each voided bill is given back in exactly one return.
    /// </summary>
    /// <remarks>
    /// Only filed returns count. A prepared return can no longer be filed with the voided bill's claim: filing
    /// recomputes its figures, the claim drops out and the prepared hash no longer matches.
    /// </remarks>
    private async Task<Gstr3bAmounts> ReadVoidedClaimReversalsAsync(
        GstReturnPeriodKey key,
        IQueryable<GstInwardLine> inward,
        CancellationToken ct)
    {
        var voided = await inward.Where(line => line.EntryKind == GstProjectionEntryKind.Reversal && line.SupplierBillId.HasValue)
            .Select(line => line.SupplierBillId!.Value)
            .Distinct()
            .ToArrayAsync(ct);
        if (voided.Length == 0)
        {
            return default;
        }

        var type = (int)GstReturnType.Gstr3b;
        var filed = (int)GstReturnStatus.Filed;
        // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
        var rows = await db.Database.SqlQuery<ReservedClaim>($"""
            SELECT credit."billId" AS bill_id, SUM((credit.amounts->>'igst')::numeric) AS igst,
                SUM((credit.amounts->>'cgst')::numeric) AS cgst,
                SUM((credit.amounts->>'sgst')::numeric) AS sgst, SUM((credit.amounts->>'cess')::numeric) AS cess
            FROM public.gst_return_periods AS period
            CROSS JOIN LATERAL jsonb_to_recordset(COALESCE(period.filed_figures_json -> 'claimedCredits', '[]'::jsonb))
                AS credit("billId" uuid, amounts jsonb)
            WHERE period.shop_id = {key.ShopId} AND period.gstin = {key.Gstin}
                AND period.return_type = {type} AND period.period_start <> {key.PeriodStart}
                AND period.status = {filed} AND credit."billId" = ANY({voided})
            GROUP BY credit."billId"
            """).ToListAsync(ct);

        // A voided credit note had reduced an earlier claim. Restoring that credit is not a Table 4B reversal, so only
        // positive heads are given back.
        return Sum(rows.Select(row => new Gstr3bAmounts(0, Math.Max(0, row.Igst), Math.Max(0, row.Cgst),
            Math.Max(0, row.Sgst), Math.Max(0, row.Cess))));
    }
}

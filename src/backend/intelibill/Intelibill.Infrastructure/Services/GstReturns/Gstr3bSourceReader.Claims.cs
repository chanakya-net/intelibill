using Intelibill.Application.Features.GstReturns.Gstr3b;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.GstReturns;

internal sealed partial class Gstr3bSourceReader
{
    private async Task<Gstr3bInwardComparison> ReadInwardComparisonAsync(
        GstReturnPeriodKey filingPeriod, Gstr2bPeriodKey key, CancellationToken ct)
    {
        var statement = await db.Gstr2bImports.AsNoTracking().Where(import => import.IsCurrent && import.ShopId == key.ShopId
            && import.RecipientGstin == key.RecipientGstin && import.ReturnPeriodValue == key.ReturnPeriod.Value)
            .Select(import => new { import.Id, import.ImportVersion, import.GeneratedOn }).SingleOrDefaultAsync(ct);
        if (statement is null)
        {
            return new(null, null, default, default, default);
        }

        var portal = await gstr2b.GetAutoPopulatedTotalsAsync(key, ct);
        var reserved = await ReadReservedBillsAsync(filingPeriod, ct);
        var claims = await ReadClaimsAsync(key, ct);
        var computedClaims = claims.Select(row => ApplyReservation(row, reserved.GetValueOrDefault(row.BillId))).ToArray();
        var acceptedCases = await ReadResolvedPortalCreditAsync(key, statement.Id, ct);
        var permanent = Sum(acceptedCases.Where(row => row.Resolution == Gstr2bCaseAction.MarkIneligible).Select(Signed));
        var deferred = Sum(acceptedCases.Where(row => row.Resolution == Gstr2bCaseAction.Defer).Select(Signed));
        return new(new Gstr3bStatementDto(key.ReturnPeriod.ToString(), statement.ImportVersion, statement.GeneratedOn),
            portal, Sum(computedClaims.Select(row => row.Claim)), permanent + Sum(claims.Select(row => row.Permanent)), deferred,
            Sum(computedClaims.Select(row => row.Held)),
            computedClaims.Where(row => row.Claim != default)
                .OrderBy(row => row.BillId).Select(row => new Gstr3bClaimDto(row.BillId, row.Claim)).ToArray());
    }

    // A frozen return only gives way to returns that reserved before it; counting later ones would change its figures.
    private async Task<Dictionary<Guid, Gstr3bAmounts>> ReadReservedBillsAsync(GstReturnPeriodKey key, CancellationToken ct)
    {
        var type = (int)GstReturnType.Gstr3b;
        var prepared = (int)GstReturnStatus.Prepared;
        var filed = (int)GstReturnStatus.Filed;
        // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
        var rows = await db.Database.SqlQuery<ReservedClaim>($"""
            SELECT credit."billId" AS bill_id, SUM((credit.amounts->>'igst')::numeric) AS igst,
                SUM((credit.amounts->>'cgst')::numeric) AS cgst,
                SUM((credit.amounts->>'sgst')::numeric) AS sgst, SUM((credit.amounts->>'cess')::numeric) AS cess
            FROM public.gst_return_periods AS period
            CROSS JOIN LATERAL jsonb_to_recordset(COALESCE(
                (CASE WHEN period.status = {filed} THEN period.filed_figures_json ELSE period.prepared_figures_json END)
                -> 'claimedCredits', '[]'::jsonb)) AS credit("billId" uuid, amounts jsonb)
            WHERE period.shop_id = {key.ShopId} AND period.gstin = {key.Gstin}
                AND period.return_type = {type} AND period.period_start <> {key.PeriodStart}
                AND period.status IN ({prepared}, {filed})
                AND NOT EXISTS (
                    SELECT 1 FROM public.gst_return_periods AS own
                    WHERE own.shop_id = period.shop_id AND own.gstin = period.gstin
                        AND own.return_type = period.return_type AND own.period_start = {key.PeriodStart}
                        AND own.status IN ({prepared}, {filed})
                        AND (COALESCE(own.prepared_at, own.filed_at) < COALESCE(period.prepared_at, period.filed_at)
                            OR COALESCE(own.prepared_at, own.filed_at) = COALESCE(period.prepared_at, period.filed_at)
                                AND own.period_start < period.period_start))
            GROUP BY credit."billId"
            """).ToListAsync(ct);
        return rows.ToDictionary(row => row.BillId, row => new Gstr3bAmounts(0, row.Igst, row.Cgst, row.Sgst, row.Cess));
    }

    private async Task<List<ClaimAmount>> ReadClaimsAsync(Gstr2bPeriodKey key, CancellationToken ct)
    {
        var evidence = Gstr2bClaimQuery.ForRegistration(db, key)
            .Where(row => row.Month == key.ReturnPeriod.Value && !row.ReverseCharge);
        var inward = db.GstInwardLines.AsNoTracking().Where(line => line.ShopId == key.ShopId && line.RecipientGstin == key.RecipientGstin
            && line.SupplierBillId.HasValue && line.EntryKind == GstProjectionEntryKind.Original);
        var bills = db.SupplierBills.AsNoTracking().Where(bill => bill.ShopId == key.ShopId && bill.RecipientGstin == key.RecipientGstin);
        var candidates =
            from match in evidence
            join bill in bills on match.SupplierBillId equals bill.Id
            join portal in db.Gstr2bLines.AsNoTracking() on match.Gstr2bLineId equals portal.Id
            join line in inward on bill.Id equals line.SupplierBillId
            where line.ItcEligibility == ItcEligibility.Eligible || line.ItcEligibility == ItcEligibility.Ineligible17_5
                || line.ItcEligibility == ItcEligibility.ReversalRule42_43
            group line by new { bill.Id, portal.Igst, portal.Cgst, portal.Sgst, portal.Cess, portal.DocumentKind } into groupRows
            select new
            {
                groupRows.Key,
                Eligible = new Gstr3bAmounts(0,
                    groupRows.Sum(l => l.ItcEligibility == ItcEligibility.Eligible ? l.ItcIgst : 0),
                    groupRows.Sum(l => l.ItcEligibility == ItcEligibility.Eligible ? l.ItcCgst : 0),
                    groupRows.Sum(l => l.ItcEligibility == ItcEligibility.Eligible ? l.ItcSgstUtgst : 0),
                    groupRows.Sum(l => l.ItcEligibility == ItcEligibility.Eligible ? l.ItcCess : 0)),
                Permanent = new Gstr3bAmounts(0,
                    groupRows.Sum(l => l.ItcEligibility != ItcEligibility.Eligible ? l.Igst : 0),
                    groupRows.Sum(l => l.ItcEligibility != ItcEligibility.Eligible ? l.Cgst : 0),
                    groupRows.Sum(l => l.ItcEligibility != ItcEligibility.Eligible ? l.SgstUtgst : 0),
                    groupRows.Sum(l => l.ItcEligibility != ItcEligibility.Eligible ? l.Cess : 0)),
            };

        var results = await candidates.ToListAsync(ct);
        return results.Select(result =>
        {
            var sign = result.Key.DocumentKind == Gstr2bDocumentKind.CreditNote ? -1 : 1;
            var portal = new Gstr3bAmounts(0,
                sign * result.Key.Igst, sign * result.Key.Cgst, sign * result.Key.Sgst, sign * result.Key.Cess);
            return new ClaimAmount(result.Key.Id, result.Eligible, result.Permanent, portal);
        }).ToList();
    }

    private async Task<List<ResolvedPortalCredit>> ReadResolvedPortalCreditAsync(Gstr2bPeriodKey key, Guid importId, CancellationToken ct)
    {
        var cases = Cases(key).Where(item => item.ReturnPeriodValue == key.ReturnPeriod.Value && item.IsCurrent
            && item.Status == Gstr2bCaseStatus.Resolved
            && (item.Resolution == Gstr2bCaseAction.Defer
                || item.Resolution == Gstr2bCaseAction.MarkIneligible && item.IneligibilityReason == Gstr2bIneligibilityReason.Section175));
        var lines = db.Gstr2bLines.AsNoTracking().Where(line => line.ImportId == importId && line.ShopId == key.ShopId
            && line.RecipientGstin == key.RecipientGstin && !line.ReverseCharge && line.ItcAvailability == Gstr2bItcAvailability.Available
            && (line.Section == Gstr2bSection.B2b || line.Section == Gstr2bSection.Cdnr));
        return await (from item in cases
                      join line in lines on (item.LinkedGstr2bLineId ?? item.Gstr2bLineId) equals line.Id
                      select new ResolvedPortalCredit(line.Id, item.Resolution, line.DocumentKind,
                          new Gstr3bAmounts(0, line.Igst, line.Cgst, line.Sgst, line.Cess)))
            .Distinct().ToListAsync(ct);
    }

    private static ClaimDelta ApplyReservation(ClaimAmount row, Gstr3bAmounts reserved)
    {
        var supported = CapClaim(row.Eligible, row.Portal);
        var claim = new Gstr3bAmounts(0, Remaining(supported.Igst, reserved.Igst), Remaining(supported.Cgst, reserved.Cgst),
            Remaining(supported.Sgst, reserved.Sgst), Remaining(supported.Cess, reserved.Cess));
        var held = new Gstr3bAmounts(0,
            Math.Max(0, row.Eligible.Igst - Math.Max(supported.Igst, reserved.Igst)),
            Math.Max(0, row.Eligible.Cgst - Math.Max(supported.Cgst, reserved.Cgst)),
            Math.Max(0, row.Eligible.Sgst - Math.Max(supported.Sgst, reserved.Sgst)),
            Math.Max(0, row.Eligible.Cess - Math.Max(supported.Cess, reserved.Cess)));
        return new ClaimDelta(row.BillId, claim, held);
    }

    private static decimal Remaining(decimal supported, decimal reserved) =>
        supported < 0 ? Math.Min(0, supported - Math.Min(0, reserved)) : Math.Max(0, supported - Math.Max(0, reserved));

    private static Gstr3bAmounts CapClaim(Gstr3bAmounts eligible, Gstr3bAmounts portal) => new(0,
        CapPositive(eligible.Igst, portal.Igst), CapPositive(eligible.Cgst, portal.Cgst),
        CapPositive(eligible.Sgst, portal.Sgst), CapPositive(eligible.Cess, portal.Cess));

    private static decimal CapPositive(decimal books, decimal portal) =>
        books <= 0 ? books : Math.Min(books, Math.Max(portal, 0));

    private static Gstr3bAmounts Signed(ResolvedPortalCredit credit) =>
        credit.Kind == Gstr2bDocumentKind.CreditNote ? default(Gstr3bAmounts) - credit.Amounts : credit.Amounts;

    private IQueryable<Gstr2bMatchCase> Cases(Gstr2bPeriodKey key) =>
        db.Gstr2bMatchCases.AsNoTracking().Where(item => item.ShopId == key.ShopId && item.RecipientGstin == key.RecipientGstin);

    private sealed record ResolvedPortalCredit(Guid LineId, Gstr2bCaseAction? Resolution, Gstr2bDocumentKind Kind, Gstr3bAmounts Amounts);
    private sealed record ReservedClaim(Guid BillId, decimal Igst, decimal Cgst, decimal Sgst, decimal Cess);
    private sealed record ClaimDelta(Guid BillId, Gstr3bAmounts Claim, Gstr3bAmounts Held);
    private sealed record ClaimAmount(Guid BillId, Gstr3bAmounts Eligible, Gstr3bAmounts Permanent, Gstr3bAmounts Portal);
}

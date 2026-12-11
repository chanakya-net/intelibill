using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.GstReturns;

internal static class Gstr2bClaimQuery
{
    internal static IQueryable<Gstr2bClaimEvidence> ForRegistration(ApplicationDbContext context, Gstr2bPeriodKey key)
    {
        var currentImports = context.Gstr2bImports.AsNoTracking()
            .Where(import => import.IsCurrent && import.ShopId == key.ShopId && import.RecipientGstin == key.RecipientGstin);
        var cases = context.Gstr2bMatchCases.AsNoTracking()
            .Where(item => item.ShopId == key.ShopId && item.RecipientGstin == key.RecipientGstin);

        var matched =
               from match in context.Gstr2bMatches.AsNoTracking()
               join import in currentImports on match.ImportId equals import.Id
               join line in context.Gstr2bLines.AsNoTracking() on match.Gstr2bLineId equals line.Id
               join bill in context.SupplierBills.AsNoTracking() on match.SupplierBillId equals bill.Id
               where line.ItcAvailability == Gstr2bItcAvailability.Available
                   && (line.Section == Gstr2bSection.B2b || line.Section == Gstr2bSection.B2ba
                       || line.Section == Gstr2bSection.Cdnr || line.Section == Gstr2bSection.Cdnra)
                   && bill.ShopId == key.ShopId
                   && bill.RecipientGstin == key.RecipientGstin
                   && bill.Status == SupplierBillStatus.Recorded
                   && bill.RecipientTaxRegime == TaxRegime.Regular
                   && bill.SupplierRegistrationType == SupplierRegistrationType.Regular
                   && bill.SupplierGstin == line.SupplierGstin
                   && bill.ReverseCharge == line.ReverseCharge
                   && (line.DocumentKind == Gstr2bDocumentKind.Invoice && bill.DocumentType == SupplierBillDocumentType.Invoice
                       || line.DocumentKind == Gstr2bDocumentKind.CreditNote && bill.DocumentType == SupplierBillDocumentType.CreditNote
                       || line.DocumentKind == Gstr2bDocumentKind.DebitNote && bill.DocumentType == SupplierBillDocumentType.DebitNote)
                   && (match.Outcome == Gstr2bMatchOutcome.Matched || match.IsUserConfirmed
                       && match.Outcome == Gstr2bMatchOutcome.MatchedWithDifference)
               select new MatchedBill { Match = match, Import = import, Line = line, Bill = bill };
        return ApplyCaseResolutions(matched, cases);
    }

    private static IQueryable<Gstr2bClaimEvidence> ApplyCaseResolutions(
        IQueryable<MatchedBill> matched,
        IQueryable<Gstr2bMatchCase> cases)
    {
        return from entry in matched
               where !cases.Any(item => item.ReturnPeriodValue == entry.Match.ReturnPeriodValue
                       && item.Status == Gstr2bCaseStatus.Resolved
                       && (item.MatchKey == entry.Match.MatchKey || item.Gstr2bLineId == entry.Line.Id
                           || item.SupplierBillId == entry.Bill.Id)
                       && (item.Resolution == Gstr2bCaseAction.MarkIneligible || item.Resolution == Gstr2bCaseAction.Defer))
                   && (!entry.Match.IsUserConfirmed || cases.Any(item => item.ReturnPeriodValue == entry.Match.ReturnPeriodValue
                       && item.IsCurrent
                       && item.LinkedGstr2bLineId == entry.Line.Id && item.LinkedSupplierBillId == entry.Bill.Id
                       && item.Status == Gstr2bCaseStatus.Resolved
                       && (item.Resolution == Gstr2bCaseAction.LinkToBill || item.Resolution == Gstr2bCaseAction.BookNewBill)))
               select new Gstr2bClaimEvidence
               {
                   SupplierBillId = entry.Bill.Id,
                   Gstr2bLineId = entry.Line.Id,
                   Month = entry.Import.ReturnPeriodValue,
                   Outcome = entry.Match.Outcome,
                   IsUserConfirmed = entry.Match.IsUserConfirmed,
                   ReverseCharge = entry.Bill.ReverseCharge,
               };
    }

    private sealed class MatchedBill
    {
        public required Gstr2bMatch Match { get; init; }
        public required Gstr2bImport Import { get; init; }
        public required Gstr2bLine Line { get; init; }
        public required SupplierBill Bill { get; init; }
    }

    internal static IQueryable<GstInwardLine> EligibleBookLines(ApplicationDbContext context, Gstr2bPeriodKey key) =>
        context.GstInwardLines.AsNoTracking().Where(line => line.ShopId == key.ShopId
            && line.RecipientGstin == key.RecipientGstin && line.SupplierBillId != null
            && line.EntryKind == GstProjectionEntryKind.Original && line.ItcEligibility == ItcEligibility.Eligible
            && (line.ItcIgst != 0 || line.ItcCgst != 0 || line.ItcSgstUtgst != 0 || line.ItcCess != 0));

    internal static async Task<DateOnly> GetFilingPeriodStartAsync(
        IGstFilingProfileReader profiles, Gstr2bPeriodKey key, CancellationToken ct)
    {
        var monthStart = key.ReturnPeriod.FirstDay;
        var profile = await profiles.InForceOnAsync(key.ShopId, monthStart, ct);
        return profile?.FilingFrequency == GstFilingFrequency.Quarterly
            ? GstReturnPeriodRules.QuarterStartOf(monthStart)
            : monthStart;
    }

    internal static bool UsesCombinedQuarterStatement(Gstr2bPeriodKey key, DateOnly periodStart) =>
        key.ReturnPeriod.FirstDay != periodStart && key.ReturnPeriod.Month % 3 == 0;

    internal static IQueryable<Guid?> EarlierClaimedBillIds(
        ApplicationDbContext context, Gstr2bPeriodKey key, DateOnly filingPeriodStart,
        bool includeCurrentPeriod = true, bool forMatching = false)
    {
        var filingStartMonth = GstReturnMonth.Of(filingPeriodStart).Value;
        var earlierReturns = context.GstReturnPeriods.AsNoTracking().Where(period => period.ShopId == key.ShopId
            && period.Gstin == key.RecipientGstin && period.ReturnType == GstReturnType.Gstr3b
            && (period.Status == GstReturnStatus.Prepared || period.Status == GstReturnStatus.Filed)
            && period.PeriodEnd < filingPeriodStart
            && (!forMatching
                || period.PreparedFiguresJson == null || !EF.Functions.JsonExists(period.PreparedFiguresJson, "claimedCredits")));
        var eligibleBookLines = EligibleBookLines(context, key);

        // Inside one return, the earliest eligible statement owns the credit regardless of preparation status.
        // An earlier independent return owns the credit only after it reaches Prepared or Filed.
        return from evidence in ForRegistration(context, key)
               where evidence.Month < key.ReturnPeriod.Value
                   && ((includeCurrentPeriod && evidence.Month >= filingStartMonth) || earlierReturns.Any(period =>
                       evidence.Month >= (period.PeriodStart.Year * 100 + period.PeriodStart.Month)
                       && evidence.Month <= (period.PeriodEnd.Year * 100 + period.PeriodEnd.Month)
                       && (includeCurrentPeriod || evidence.Month == (period.PeriodEnd.Year * 100 + period.PeriodEnd.Month))))
                   && eligibleBookLines.Any(line => line.SupplierBillId == evidence.SupplierBillId)
               select (Guid?)evidence.SupplierBillId;
    }

    // A frozen GSTR-3B owns the credit it lists; only a supplier amendment can bring that bill back to matching.
    internal static async Task<IReadOnlyList<Guid>> ClaimedInEarlierReturnsAsync(
        ApplicationDbContext context,
        Gstr2bPeriodKey key,
        DateOnly filingPeriodStart,
        CancellationToken ct)
    {
        var type = (int)GstReturnType.Gstr3b;
        var prepared = (int)GstReturnStatus.Prepared;
        var filed = (int)GstReturnStatus.Filed;
        // Raw SQL reason: Pending EF conversion: preserve this legacy JSON projection and its exact null, snapshot and digest semantics.
        return await context.Database.SqlQuery<Guid>($"""
            SELECT DISTINCT credit."billId" AS "Value"
            FROM public.gst_return_periods AS period
            CROSS JOIN LATERAL jsonb_to_recordset(COALESCE(
                (CASE WHEN period.status = {filed} THEN period.filed_figures_json ELSE period.prepared_figures_json END)
                -> 'claimedCredits', '[]'::jsonb)) AS credit("billId" uuid)
            WHERE period.shop_id = {key.ShopId} AND period.gstin = {key.RecipientGstin}
                AND period.return_type = {type} AND period.status IN ({prepared}, {filed})
                AND period.period_end < {filingPeriodStart}
            """).ToListAsync(ct);
    }

    internal static async Task<IReadOnlyList<string>> AmendedDocumentRefsAsync(
        ApplicationDbContext context,
        Gstr2bPeriodKey key,
        CancellationToken ct)
    {
        var amendments = await (from line in context.Gstr2bLines.AsNoTracking()
                                join import in context.Gstr2bImports.AsNoTracking() on line.ImportId equals import.Id
                                where import.IsCurrent && import.ShopId == key.ShopId
                                    && import.RecipientGstin == key.RecipientGstin
                                    && import.ReturnPeriodValue == key.ReturnPeriod.Value
                                    && (line.Section == Gstr2bSection.B2ba || line.Section == Gstr2bSection.Cdnra)
                                    && line.SupplierGstin != null
                                select new { line.SupplierGstin, line.DocumentNumber, line.OriginalDocumentNumber })
            .ToListAsync(ct);
        return amendments
            .SelectMany(line => new[] { line.DocumentNumber, line.OriginalDocumentNumber ?? line.DocumentNumber }
                .Select(number => DocumentRef(line.SupplierGstin!, SupplierDocumentNumber.Normalize(number))))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    internal static string DocumentRef(string supplierGstin, string documentNumberKey) =>
        supplierGstin + "|" + documentNumberKey;
}

internal sealed class Gstr2bClaimEvidence
{
    public Guid SupplierBillId { get; init; }
    public Guid Gstr2bLineId { get; init; }
    public int Month { get; init; }
    public Gstr2bMatchOutcome Outcome { get; init; }
    public bool IsUserConfirmed { get; init; }
    public bool ReverseCharge { get; init; }
}

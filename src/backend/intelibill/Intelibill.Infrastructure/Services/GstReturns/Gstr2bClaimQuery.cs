using Intelibill.Application.Features.Shops.GstFilingProfile;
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

        return from match in context.Gstr2bMatches.AsNoTracking()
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
                   && !cases.Any(item => item.ReturnPeriodValue == match.ReturnPeriodValue
                       && item.Status == Gstr2bCaseStatus.Resolved
                       && (item.MatchKey == match.MatchKey || item.Gstr2bLineId == line.Id || item.SupplierBillId == bill.Id)
                       && (item.Resolution == Gstr2bCaseAction.MarkIneligible || item.Resolution == Gstr2bCaseAction.Defer))
                   && (!match.IsUserConfirmed || cases.Any(item => item.ReturnPeriodValue == match.ReturnPeriodValue && item.IsCurrent
                       && item.LinkedGstr2bLineId == line.Id && item.LinkedSupplierBillId == bill.Id
                       && item.Status == Gstr2bCaseStatus.Resolved
                       && (item.Resolution == Gstr2bCaseAction.LinkToBill || item.Resolution == Gstr2bCaseAction.BookNewBill)))
               select new Gstr2bClaimEvidence
               {
                   SupplierBillId = bill.Id,
                   Gstr2bLineId = line.Id,
                   Month = import.ReturnPeriodValue,
                   Outcome = match.Outcome,
                   IsUserConfirmed = match.IsUserConfirmed,
                   ReverseCharge = bill.ReverseCharge,
               };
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
            && (!forMatching || period.PreparedFiguresJson == null || !EF.Functions.JsonExists(period.PreparedFiguresJson, "claimedCredits")));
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

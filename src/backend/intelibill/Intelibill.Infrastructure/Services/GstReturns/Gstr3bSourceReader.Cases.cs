using Intelibill.Application.Features.GstReturns.Gstr3b;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.GstReturns;

#pragma warning disable CA1506 // Keep the existing scoped dependencies and transaction boundary.
internal sealed partial class Gstr3bSourceReader
#pragma warning restore CA1506
{
    private async Task<Gstr3bCaseEvidence> ReadCaseEvidenceAsync(
        GstReturnPeriodKey key, IQueryable<GstInwardLine> inward, Gstr2bPeriodKey statement, bool hasStatement, CancellationToken ct)
    {
        var open = Cases(statement).Where(item => item.ReturnPeriodValue == statement.ReturnPeriod.Value
            && item.IsCurrent && item.Status == Gstr2bCaseStatus.Open);
        var openCount = hasStatement ? await open.CountAsync(ct) : 0;
        var pending = hasStatement
            ? await ReadPendingAsync(statement, open, ct)
            : await ReadUncomparedBillsAsync(inward, ct);
        var onlyInBooks = Sum(pending.Where(item => item.BooksOnly).Select(item => item.Amounts));
        var references = await ReadMissingReferencesAsync(inward, ct);
        var suggestions = await ReadReclaimSuggestionsAsync(key, statement, ct);
        return new Gstr3bCaseEvidence(openCount, pending.Count(item => item.BooksOnly),
            onlyInBooks, Sum(pending.Select(item => item.Amounts)), suggestions.Sample, references, suggestions.Total);
    }

    private async Task<List<PendingBill>> ReadPendingAsync(
        Gstr2bPeriodKey statement, IQueryable<Gstr2bMatchCase> open, CancellationToken ct)
    {
        var matches = from match in db.Gstr2bMatches.AsNoTracking()
                      join import in db.Gstr2bImports.AsNoTracking() on match.ImportId equals import.Id
                      where match.ShopId == statement.ShopId && match.RecipientGstin == statement.RecipientGstin
                          && match.ReturnPeriodValue == statement.ReturnPeriod.Value && match.SupplierBillId.HasValue && import.IsCurrent
                          && open.Any(item => item.MatchKey == match.MatchKey)
                      select match;
        var lines = db.GstInwardLines.AsNoTracking().Where(line => line.ShopId == statement.ShopId
            && line.RecipientGstin == statement.RecipientGstin && line.SupplierBillId.HasValue && !line.ReverseCharge
            && line.EntryKind == GstProjectionEntryKind.Original && line.ItcEligibility == ItcEligibility.Eligible
            && matches.Any(match => match.SupplierBillId == line.SupplierBillId));
        var groups = lines.GroupBy(line => line.SupplierBillId)
            .Select(group => new
            {
                BillId = group.Key,
                Amounts = new Gstr3bAmounts(0, group.Sum(line => line.ItcIgst), group.Sum(line => line.ItcCgst),
                    group.Sum(line => line.ItcSgstUtgst), group.Sum(line => line.ItcCess)),
            });
        return await groups.Select(group => new PendingBill(matches.Any(match => match.SupplierBillId == group.BillId
            && match.Outcome == Gstr2bMatchOutcome.OnlyInBooks && open.Any(item => item.MatchKey == match.MatchKey
                && item.CurrentOutcome == Gstr2bMatchOutcome.OnlyInBooks)), group.Amounts)).ToListAsync(ct);
    }

    private static Task<List<PendingBill>> ReadUncomparedBillsAsync(IQueryable<GstInwardLine> inward, CancellationToken ct) =>
        inward.Where(line => line.SupplierBillId.HasValue && !line.ReverseCharge && line.ItcEligibility == ItcEligibility.Eligible)
            .GroupBy(line => line.SupplierBillId)
            .Where(group => group.Sum(line => line.ItcIgst + line.ItcCgst + line.ItcSgstUtgst + line.ItcCess) != 0)
            .Select(group => new PendingBill(true, new Gstr3bAmounts(0, group.Sum(line => line.ItcIgst),
                group.Sum(line => line.ItcCgst), group.Sum(line => line.ItcSgstUtgst), group.Sum(line => line.ItcCess))))
            .ToListAsync(ct);

    private static async Task<List<Gstr3bRcmReferenceDto>> ReadMissingReferencesAsync(
        IQueryable<GstInwardLine> inward, CancellationToken ct) =>
        await inward.Where(line => line.ReverseCharge && line.SupplierRegType == SupplierRegistrationType.Unregistered)
            .GroupBy(line => new
            {
                line.SupplierBillId,
                line.ExpenseId,
                line.DocNumber,
                NumberMissing = line.ExternalSelfInvoiceNumber == null || line.ExternalSelfInvoiceNumber == "",
                DateMissing = !line.ExternalSelfInvoiceDate.HasValue,
            })
            .Where(group => (group.Key.NumberMissing || group.Key.DateMissing)
                && group.Sum(line => line.Igst + line.Cgst + line.SgstUtgst + line.Cess) != 0)
            .OrderBy(group => group.Key.DocNumber).ThenBy(group => group.Key.SupplierBillId).ThenBy(group => group.Key.ExpenseId)
            .Select(group => new Gstr3bRcmReferenceDto(group.Key.DocNumber, group.Key.NumberMissing, group.Key.DateMissing))
            .ToListAsync(ct);

    private async Task<ReclaimEvidence> ReadReclaimSuggestionsAsync(
        GstReturnPeriodKey key, Gstr2bPeriodKey statement, CancellationToken ct)
    {
        var first = GstReturnMonth.Of(key.PeriodStart);
        var middle = key.PeriodKind == GstPeriodKind.Quarter ? GstReturnMonth.Of(key.PeriodStart.AddMonths(1)) : first;
        var end = statement.ReturnPeriod;
        var filed = Periods(key).Where(period => period.Status == GstReturnStatus.Filed && period.PeriodEnd < key.PeriodStart);
        var cases = Cases(statement).Where(item => item.Resolution == Gstr2bCaseAction.Defer
            && (item.DeferredToPeriod == first || item.DeferredToPeriod == middle || item.DeferredToPeriod == end)
            && filed.Any(period => item.ReturnPeriodValue >= period.PeriodStart.Year * 100 + period.PeriodStart.Month
                && item.ReturnPeriodValue <= period.PeriodEnd.Year * 100 + period.PeriodEnd.Month));
        var query = from item in cases
                    join line in db.Gstr2bLines.AsNoTracking() on item.Gstr2bLineId equals line.Id
                    join import in db.Gstr2bImports.AsNoTracking() on line.ImportId equals import.Id
                    where import.IsCurrent && !line.ReverseCharge && line.ItcAvailability == Gstr2bItcAvailability.Available
                        && (line.Section == Gstr2bSection.B2b || line.Section == Gstr2bSection.Cdnr)
                    orderby item.ReturnPeriodValue, item.Id
                    select new { item.Id, item.SupplierBillId, Line = line };
        var total = await query.CountAsync(ct);
        var candidates = total == 0 ? [] : await query.Take(100).ToListAsync(ct);
        var sample = candidates.Select(item => new Gstr3bReclaimSuggestionDto(item.Id, item.SupplierBillId,
            item.Line.SupplierGstin, item.Line.DocumentNumber, Signed(new ResolvedPortalCredit(item.Line.Id, Gstr2bCaseAction.Defer,
                item.Line.DocumentKind, new Gstr3bAmounts(0, item.Line.Igst, item.Line.Cgst, item.Line.Sgst, item.Line.Cess))))).ToArray();
        return new ReclaimEvidence(total, sample);
    }

    private sealed record ReclaimEvidence(int Total, Gstr3bReclaimSuggestionDto[] Sample);

    private sealed record PendingBill(bool BooksOnly, Gstr3bAmounts Amounts);
}

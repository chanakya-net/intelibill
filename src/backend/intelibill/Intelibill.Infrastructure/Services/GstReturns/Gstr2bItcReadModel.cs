using Intelibill.Application.Features.GstReturns.Gstr2b.ReadModels;
using Intelibill.Application.Features.GstReturns.Gstr2b.Parsing;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.GstReturns;

internal sealed class Gstr2bItcReadModel(
    ApplicationDbContext context, IGstr2bRepository repository, IGstFilingProfileReader filingProfiles) : IGstr2bItcReadModel
{
    public async Task<IReadOnlyList<Gstr2bItcClaim>> ListClaimsAsync(Gstr2bPeriodKey key, CancellationToken ct)
    {
        var periodStart = await Gstr2bClaimQuery.GetFilingPeriodStartAsync(filingProfiles, key, ct);
        var quarterEnd = Gstr2bClaimQuery.UsesCombinedQuarterStatement(key, periodStart);
        var earlierBillIds = Gstr2bClaimQuery.EarlierClaimedBillIds(context, key, periodStart, includeCurrentPeriod: !quarterEnd);
        var eligibleLines = Gstr2bClaimQuery.EligibleBookLines(context, key)
            .GroupBy(line => line.SupplierBillId)
            .Select(group => new
            {
                SupplierBillId = group.Key,
                TaxableValue = group.Sum(line => line.TaxableValue),
                Igst = group.Sum(line => line.ItcIgst),
                Cgst = group.Sum(line => line.ItcCgst),
                Sgst = group.Sum(line => line.ItcSgstUtgst),
                Cess = group.Sum(line => line.ItcCess),
            });
        var evidence = Gstr2bClaimQuery.ForRegistration(context, key)
            .Where(item => item.Month == key.ReturnPeriod.Value && !earlierBillIds.Contains(item.SupplierBillId));

        return await (from match in evidence
                      join credit in eligibleLines on match.SupplierBillId equals credit.SupplierBillId
                      orderby match.SupplierBillId
                      select new Gstr2bItcClaim(match.SupplierBillId, match.Gstr2bLineId, match.Outcome,
                          match.IsUserConfirmed, match.ReverseCharge,
                          new Gstr2bAmounts(credit.TaxableValue, credit.Igst, credit.Cgst, credit.Sgst, credit.Cess)))
            .ToListAsync(ct);
    }

    public async Task<Gstr2bAutoPopulatedTotals> GetAutoPopulatedTotalsAsync(Gstr2bPeriodKey key, CancellationToken ct)
    {
        var import = await context.Gstr2bImports.AsNoTracking()
            .Where(item => item.ShopId == key.ShopId && item.RecipientGstin == key.RecipientGstin
                && item.ReturnPeriodValue == key.ReturnPeriod.Value && item.IsCurrent)
            .Select(item => new { item.Id, item.RawDocument })
            .SingleOrDefaultAsync(ct);
        if (import is null)
        {
            return new([], []);
        }

        var documents = await context.Gstr2bLines.AsNoTracking()
            .Where(line => line.ShopId == key.ShopId && line.RecipientGstin == key.RecipientGstin && line.ImportId == import.Id)
            .GroupBy(line => new
            {
                line.Section,
                line.ItcAvailability,
                line.ReverseCharge,
                IsCreditNote = line.DocumentKind == Gstr2bDocumentKind.CreditNote,
            })
            .Select(lines => new PortalDocumentGroup(
                new Gstr2bAmendmentGroup(lines.Key.Section, lines.Key.ItcAvailability, lines.Key.ReverseCharge, lines.Key.IsCreditNote),
                lines.Count(),
                new Gstr2bAmounts(lines.Sum(line => line.TaxableValue), lines.Sum(line => line.Igst), lines.Sum(line => line.Cgst),
                    lines.Sum(line => line.Sgst), lines.Sum(line => line.Cess))))
            .ToListAsync(ct);
        return CombinePortalAmounts(documents, import.RawDocument);
    }

    private static Gstr2bAutoPopulatedTotals CombinePortalAmounts(IReadOnlyList<PortalDocumentGroup> documents, string raw)
    {
        var groups = documents.Where(group => Gstr2bPortalAmendments.IsAmendment(group.Key.Section)).Select(group => group.Key).ToArray();
        var deltas = groups.Length == 0
            ? new Dictionary<Gstr2bAmendmentGroup, Gstr2bAmounts>()
            : Gstr2bPortalAmendments.ReadTaxDeltas(raw, groups);
        var complete = new List<PortalDocumentGroup>();
        var missing = new HashSet<Gstr2bSection>();
        foreach (var group in documents)
        {
            if (!Gstr2bPortalAmendments.IsAmendment(group.Key.Section))
            {
                complete.Add(group with { Amounts = WithDocumentSign(group) });
            }
            else if (deltas.TryGetValue(group.Key, out var delta))
            {
                complete.Add(group with { Amounts = delta });
            }
            else
            {
                missing.Add(group.Key.Section);
            }
        }

        var buckets = complete.GroupBy(group => new { group.Key.Section, group.Key.Availability, group.Key.ReverseCharge })
            .OrderBy(group => group.Key.Section).ThenBy(group => group.Key.Availability).ThenBy(group => group.Key.ReverseCharge)
            .Select(group => new Gstr2bAutoPopulatedBucket(
                group.Key.Section,
                group.Key.Availability,
                group.Key.ReverseCharge,
                group.Sum(item => item.Count),
                new Gstr2bAmounts(group.Sum(item => item.Amounts.TaxableValue), group.Sum(item => item.Amounts.Igst),
                    group.Sum(item => item.Amounts.Cgst), group.Sum(item => item.Amounts.Sgst), group.Sum(item => item.Amounts.Cess))))
            .ToArray();
        return new(buckets, missing.Order().ToArray());
    }

    private static Gstr2bAmounts WithDocumentSign(PortalDocumentGroup group) =>
        group.Key.IsCreditNote
            ? new Gstr2bAmounts(
                -group.Amounts.TaxableValue,
                -group.Amounts.Igst,
                -group.Amounts.Cgst,
                -group.Amounts.Sgst,
                -group.Amounts.Cess)
            : group.Amounts;

    public async Task<Gstr2bItcStatus> GetStatusAsync(Gstr2bPeriodKey key, CancellationToken ct)
    {
        var current = await repository.GetCurrentAsync(key, ct);
        if (current is null)
        {
            return new(false, null, null, 0);
        }

        return new(true, current.ImportVersion, current.GeneratedOn, await repository.CountOpenCasesAsync(key, ct));
    }

    private sealed record PortalDocumentGroup(Gstr2bAmendmentGroup Key, int Count, Gstr2bAmounts Amounts);
}

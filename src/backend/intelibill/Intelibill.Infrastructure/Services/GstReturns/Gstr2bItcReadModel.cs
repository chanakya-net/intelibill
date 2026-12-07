using Intelibill.Application.Features.GstReturns.Gstr2b.ReadModels;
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
        var earlierBillIds = Gstr2bClaimQuery.EarlierClaimedBillIds(context, key, periodStart);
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
        var totals = await (
            from import in context.Gstr2bImports.AsNoTracking()
            join line in context.Gstr2bLines.AsNoTracking() on import.Id equals line.ImportId
            where import.ShopId == key.ShopId && import.RecipientGstin == key.RecipientGstin
                && import.ReturnPeriodValue == key.ReturnPeriod.Value && import.IsCurrent
            group line by new { line.Section, line.ItcAvailability, line.ReverseCharge } into lines
            orderby lines.Key.Section, lines.Key.ItcAvailability, lines.Key.ReverseCharge
            select new Gstr2bAutoPopulatedBucket(
                lines.Key.Section,
                lines.Key.ItcAvailability,
                lines.Key.ReverseCharge,
                lines.Count(),
                new Gstr2bAmounts(
                    lines.Sum(line => line.DocumentKind == Gstr2bDocumentKind.CreditNote ? -line.TaxableValue : line.TaxableValue),
                    lines.Sum(line => line.DocumentKind == Gstr2bDocumentKind.CreditNote ? -line.Igst : line.Igst),
                    lines.Sum(line => line.DocumentKind == Gstr2bDocumentKind.CreditNote ? -line.Cgst : line.Cgst),
                    lines.Sum(line => line.DocumentKind == Gstr2bDocumentKind.CreditNote ? -line.Sgst : line.Sgst),
                    lines.Sum(line => line.DocumentKind == Gstr2bDocumentKind.CreditNote ? -line.Cess : line.Cess))))
            .ToListAsync(ct);
        return new(totals);
    }

    public async Task<Gstr2bItcStatus> GetStatusAsync(Gstr2bPeriodKey key, CancellationToken ct)
    {
        var current = await repository.GetCurrentAsync(key, ct);
        if (current is null)
            return new(false, null, null, 0);

        return new(true, current.ImportVersion, current.GeneratedOn, await repository.CountOpenCasesAsync(key, ct));
    }
}

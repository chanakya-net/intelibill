using Intelibill.Application.Features.GstReturns.Gstr3b;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.GstReturns;

internal sealed partial class Gstr3bSourceReader
{
    private async Task<Gstr3bRcmDocumentDto[]> ReadRcmDocumentsAsync(
        GstReturnPeriodKey key, GstReturnMonth end, CancellationToken ct)
    {
        var projects = EligibleRcmLines(key, end)
            .GroupBy(line => line.SupplierBillId ?? line.ExpenseId)
            .Select(group => new
            {
                group.Key,
                Number = group.Max(line => line.DocNumber),
                Date = group.Max(line => line.DocDate),
                Igst = group.Sum(line => line.Igst),
                Cgst = group.Sum(line => line.Cgst),
                Sgst = group.Sum(line => line.SgstUtgst),
                Cess = group.Sum(line => line.Cess),
            });
        var offsets =
            from entry in db.Gstr3bAdjustments.AsNoTracking()
            join period in Periods(key) on entry.ReturnPeriodId equals period.Id
            where entry.ShopId == key.ShopId && entry.RcmDocumentId.HasValue
            group entry by entry.RcmDocumentId into entries
            select new
            {
                entries.Key,
                Igst = entries.Sum(entry => entry.ReversesAdjustmentId.HasValue ? -entry.Igst : entry.Igst),
                Cgst = entries.Sum(entry => entry.ReversesAdjustmentId.HasValue ? -entry.Cgst : entry.Cgst),
                Sgst = entries.Sum(entry => entry.ReversesAdjustmentId.HasValue ? -entry.Sgst : entry.Sgst),
                Cess = entries.Sum(entry => entry.ReversesAdjustmentId.HasValue ? -entry.Cess : entry.Cess),
            };
        // DefaultIfEmpty projects null SQL scalars when a document has no recorded offsets.
        return await (from project in projects
                      join offset in offsets on project.Key equals offset.Key into applied
                      from offset in applied.DefaultIfEmpty()
                      where project.Igst > ((decimal?)offset!.Igst ?? 0m) || project.Cgst > ((decimal?)offset!.Cgst ?? 0m)
                          || project.Sgst > ((decimal?)offset!.Sgst ?? 0m) || project.Cess > ((decimal?)offset!.Cess ?? 0m)
                      orderby project.Date descending, project.Number, project.Key
                      select new Gstr3bRcmDocumentDto(project.Key!.Value, project.Number, project.Date))
            .Take(100).ToArrayAsync(ct);
    }
    private IQueryable<GstInwardLine> EligibleRcmLines(GstReturnPeriodKey key, GstReturnMonth end) =>
        db.GstInwardLines.AsNoTracking().Where(line => line.ShopId == key.ShopId
            && line.RecipientGstin == key.Gstin && line.RecipientTaxRegime == TaxRegime.Regular
            && line.ReturnPeriod <= end.Value
            && line.BookingDate <= key.PeriodEnd && line.ReverseCharge && line.ItcEligibility == ItcEligibility.Eligible
            && (line.SupplierBillId.HasValue || line.ExpenseId.HasValue)
            && (line.SupplierRegType != SupplierRegistrationType.Unregistered
                || line.ExternalSelfInvoiceNumber != null && line.ExternalSelfInvoiceNumber != ""
                    && line.ExternalSelfInvoiceDate.HasValue));

    private async Task<Dictionary<Guid, Gstr3bAmounts>> ReadRcmClaimCapsAsync(
        GstReturnPeriodKey key, Guid periodId, GstReturnMonth end, Guid[] documentIds, CancellationToken ct)
    {
        if (documentIds.Length == 0)
        {
            return [];
        }

        var available = await EligibleRcmLines(key, end)
            .Where(line => documentIds.Contains((line.SupplierBillId ?? line.ExpenseId)!.Value))
            .GroupBy(line => line.SupplierBillId ?? line.ExpenseId)
            .Select(group => new
            {
                Id = group.Key!.Value,
                Amount = new Gstr3bAmounts(0, group.Sum(line => line.Igst), group.Sum(line => line.Cgst),
                    group.Sum(line => line.SgstUtgst), group.Sum(line => line.Cess)),
            }).ToListAsync(ct);
        var used = await (from entry in db.Gstr3bAdjustments.AsNoTracking()
                          join period in Periods(key) on entry.ReturnPeriodId equals period.Id
                          where entry.ShopId == key.ShopId && entry.ReturnPeriodId != periodId && entry.RcmDocumentId.HasValue
                              && documentIds.Contains(entry.RcmDocumentId.Value)
                          group entry by entry.RcmDocumentId into entries
                          select new
                          {
                              Id = entries.Key!.Value,
                              Amount = new Gstr3bAmounts(0,
                                  entries.Sum(entry => entry.ReversesAdjustmentId.HasValue ? -entry.Igst : entry.Igst),
                                  entries.Sum(entry => entry.ReversesAdjustmentId.HasValue ? -entry.Cgst : entry.Cgst),
                                  entries.Sum(entry => entry.ReversesAdjustmentId.HasValue ? -entry.Sgst : entry.Sgst),
                                  entries.Sum(entry => entry.ReversesAdjustmentId.HasValue ? -entry.Cess : entry.Cess)),
                          }).ToDictionaryAsync(row => row.Id, row => row.Amount, ct);
        return available.ToDictionary(row => row.Id, row => row.Amount - used.GetValueOrDefault(row.Id));
    }
}

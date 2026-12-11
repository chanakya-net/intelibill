using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.GstReturns;

internal sealed partial class Gstr3bSourceReader
{
    private async Task<ILookup<RegisteredDocument, GstBuyerRegistrationType>> ReadBuyerClassesAsync(
        GstReturnPeriodKey key, string state, CancellationToken ct)
    {
        var originals = await OutwardLines(key)
            .Where(line => line.EntryKind == GstLedgerEntryKind.Original && line.IsInterstate
                && line.PlaceOfSupply != state && line.BuyerGstin != null && !line.ReverseCharge
                && line.SupplyClass == GstSupplyClass.Taxable && line.RatePercent > 0)
            .Select(line => new
            {
                line.DocKind,
                line.DocNumber,
                line.DocDate,
                line.BuyerGstin,
                line.PlaceOfSupply,
                line.BuyerRegType,
            })
            .Distinct().ToListAsync(ct);
        return originals.ToLookup(line => new RegisteredDocument(line.DocKind, line.DocNumber, line.DocDate,
            line.BuyerGstin ?? string.Empty, line.PlaceOfSupply), line => line.BuyerRegType);
    }

    private static RegisteredComparison MapRegisteredPos(
        string state, IEnumerable<Gstr1B2bInvoice> invoices, IEnumerable<Gstr1CreditNote> notes,
        ILookup<RegisteredDocument, GstBuyerRegistrationType> classes)
    {
        var documents = invoices.Where(row => row.PlaceOfSupply != state)
            .Select(row => (Key: new RegisteredDocument(GstDocumentKind.Invoice,
                row.InvoiceNumber, row.InvoiceDate, row.RecipientGstin, row.PlaceOfSupply), Values: Sum(row.Items.Select(Amounts))))
            .Concat(notes.Where(row => row.PlaceOfSupply != state && row.RecipientGstin is not null)
                .Select(row => (Key: new RegisteredDocument(GstDocumentKind.CreditNote,
                    row.NoteNumber, row.NoteDate, row.RecipientGstin ?? string.Empty, row.PlaceOfSupply),
                    Values: default(Gstr3bAmounts) - Sum(row.Items.Select(Amounts)))));
        var flags = documents.Select(doc => new
        {
            doc.Key.PlaceOfSupply,
            Candidates = classes[doc.Key].Distinct().ToArray(),
            Amounts = PosOnly(doc.Values),
        }).ToArray();
        var mapped = flags.Where(item => item.Candidates is [GstBuyerRegistrationType.Composition or GstBuyerRegistrationType.Uin])
            .GroupBy(item => (item.PlaceOfSupply, item.Candidates[0]))
            .ToDictionary(group => group.Key, group => Sum(group.Select(item => item.Amounts)));
        return new RegisteredComparison(flags.Any(item => item.Candidates.Length != 1), mapped);
    }

    private sealed record RegisteredDocument(GstDocumentKind Kind, string Number, DateOnly Date, string Gstin, string PlaceOfSupply);

    private sealed record RegisteredComparison(
        bool Unavailable, IReadOnlyDictionary<(string PlaceOfSupply, GstBuyerRegistrationType BuyerType), Gstr3bAmounts> Amounts);
}

using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.GstReturns.Gstr1.Services;

/// <summary>
/// Builds Table 9B credit notes: CDNR (registered buyers) and CDNUR (unregistered B2CL credit notes).
/// Portal values are reported as positive amounts with <c>ntty = "C"</c>.
/// </summary>
public static class Gstr1CreditNoteSectionBuilder
{
#pragma warning disable CA1062 // An explicit null guard on documents would change exception behavior.
    public static IReadOnlyList<Gstr1CreditNote> BuildCdnr(IReadOnlyList<ClassifiedGstr1Document> documents)
    {
        var results = new List<Gstr1CreditNote>();

        foreach (var doc in documents)
        {
            if (doc.IsCancelled
                || doc.DocKind != GstDocumentKind.CreditNote
                || !doc.IsRegisteredBuyer
                || doc.AlreadyReportedInIff)
            {
                continue;
            }

            var items = Gstr1B2bSectionBuilder.BuildRateItems(doc.Lines, negate: true);
            if (items.Count == 0)
            {
                continue;
            }

            results.Add(new Gstr1CreditNote(
                doc.BuyerGstin,
                doc.RecipientName,
                "R",
                doc.DocNumber,
                doc.DocDate,
                doc.DocumentValue,
                doc.PlaceOfSupply,
                doc.ReverseCharge,
                "R",
                doc.CarriedForwardFrom,
                items));
        }

        return results
            .OrderBy(note => note.RecipientGstin, StringComparer.Ordinal)
            .ThenBy(note => note.NoteDate)
            .ThenBy(note => note.NoteNumber, StringComparer.Ordinal)
            .ToArray();
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on documents would change exception behavior.
    public static IReadOnlyList<Gstr1CreditNote> BuildCdnur(IReadOnlyList<ClassifiedGstr1Document> documents)
    {
        var results = new List<Gstr1CreditNote>();

        foreach (var doc in documents)
        {
            if (doc.IsCancelled
                || doc.DocKind != GstDocumentKind.CreditNote
                || doc.IsRegisteredBuyer
                || !doc.IsB2cl)
            {
                continue;
            }

            var items = Gstr1B2bSectionBuilder.BuildRateItems(doc.Lines, negate: true);
            if (items.Count == 0)
            {
                continue;
            }

            results.Add(new Gstr1CreditNote(
                null,
                null,
                "B2CL",
                doc.DocNumber,
                doc.DocDate,
                doc.DocumentValue,
                doc.PlaceOfSupply,
                false,
                "B2CL",
                doc.CarriedForwardFrom,
                items));
        }

        return results
            .OrderBy(note => note.NoteDate)
            .ThenBy(note => note.NoteNumber, StringComparer.Ordinal)
            .ToArray();
    }
#pragma warning restore CA1062
}

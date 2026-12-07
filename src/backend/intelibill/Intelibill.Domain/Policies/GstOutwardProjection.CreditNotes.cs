using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Policies;

public static partial class GstOutwardProjection
{
    /// <summary>Negative outward GST ledger rows for an issued credit note.</summary>
    public static IReadOnlyList<GstOutwardLine> ForCreditNote(
        Guid shopId,
        Guid saleReturnId,
        IssuedCreditNoteSnapshot note,
        GstReturnMonth returnPeriod)
    {
        ArgumentNullException.ThrowIfNull(note);
        ValidateCreditNoteInputs(shopId, saleReturnId, note, returnPeriod);

        var buyerRegType = ResolveBuyerRegistrationType(note.Buyer);
        var projected = ProjectCreditNoteLines(shopId, saleReturnId, note, returnPeriod, buyerRegType);
        VerifyCreditNoteTotals(note, projected);

        return projected;
    }

    /// <summary>
    /// Append-only cancellation rows that negate earlier credit-note ledger rows while keeping each
    /// reversed row's original <see cref="GstOutwardLine.ReturnPeriod"/>.
    /// </summary>
    public static IReadOnlyList<GstOutwardLine> ForCreditNoteCancellation(
        IReadOnlyList<GstOutwardLine> originalRows)
    {
        ArgumentNullException.ThrowIfNull(originalRows);
        if (originalRows.Count == 0)
        {
            throw new InvalidOperationException("At least one original credit-note ledger row is required to cancel.");
        }

        var first = originalRows[0];
        var cancellations = new List<GstOutwardLine>(originalRows.Count);
        foreach (var row in originalRows)
        {
            ValidateCancellableCreditNoteRow(row, first.ShopId, first.SaleReturnId);
            cancellations.Add(GstOutwardLine.Create(
                shopId: row.ShopId,
                gstin: row.Gstin,
                sellerTaxRegime: row.SellerTaxRegime,
                docKind: row.DocKind,
                entryKind: GstLedgerEntryKind.Cancellation,
                reversesLineId: row.Id,
                docType: row.DocType,
                docSeries: row.DocSeries,
                docNumber: row.DocNumber,
                docDate: row.DocDate,
                returnPeriod: row.GetReturnMonth(),
                fiscalYearStart: row.FiscalYearStart,
                saleId: null,
                saleReturnId: row.SaleReturnId,
                originalDocNumber: row.OriginalDocNumber,
                originalDocDate: row.OriginalDocDate,
                buyerGstin: row.BuyerGstin,
                buyerStateCode: row.BuyerStateCode,
                buyerRegType: row.BuyerRegType,
                placeOfSupply: row.PlaceOfSupply,
                isInterstate: row.IsInterstate,
                reverseCharge: row.ReverseCharge,
                lineNumber: row.LineNumber,
                supplyClass: row.SupplyClass,
                needsClassReview: row.NeedsClassReview,
                hsnSac: row.HsnSac,
                uqc: row.Uqc,
                quantity: -row.Quantity,
                ratePercent: row.RatePercent,
                taxableValue: -row.TaxableValue,
                igst: -row.Igst,
                cgst: -row.Cgst,
                sgstUtgst: -row.SgstUtgst,
                cess: -row.Cess,
                isUnionTerritoryTax: row.IsUnionTerritoryTax,
                invoiceValue: -row.InvoiceValue,
                snapshotVersion: row.SnapshotVersion));
        }

        return cancellations;
    }

    private static void ValidateCreditNoteInputs(
        Guid shopId,
        Guid saleReturnId,
        IssuedCreditNoteSnapshot note,
        GstReturnMonth returnPeriod)
    {
        if (shopId == Guid.Empty || saleReturnId == Guid.Empty)
        {
            throw new InvalidOperationException("Shop id and sale return id are required to project a credit note.");
        }

        if (note.Nature != DocumentNature.CreditNote)
        {
            throw new InvalidOperationException("Only CreditNote snapshots can project credit-note ledger lines.");
        }

        if (note.Seller.TaxRegime != TaxRegime.Regular || string.IsNullOrWhiteSpace(note.Seller.Gstin))
        {
            throw new InvalidOperationException("A GST credit note must belong to a Regular seller with a GSTIN.");
        }

        if (!returnPeriod.IsValidGstPeriod)
        {
            throw new InvalidOperationException("The return period must be a valid GST month (2017-07 or later).");
        }

        if (note.Lines.Count == 0 || note.Totals.NoteValue < 0m)
        {
            throw new InvalidOperationException("A GST credit note must have at least one line and non-negative value.");
        }

        if (string.IsNullOrWhiteSpace(note.Original.Number))
        {
            throw new InvalidOperationException("A GST credit note must reference the original invoice number.");
        }
    }

    private static List<GstOutwardLine> ProjectCreditNoteLines(
        Guid shopId,
        Guid saleReturnId,
        IssuedCreditNoteSnapshot note,
        GstReturnMonth returnPeriod,
        GstBuyerRegistrationType buyerRegType)
    {
        var seenLineNumbers = new HashSet<int>();
        var rows = new List<GstOutwardLine>(note.Lines.Count);

        foreach (var line in note.Lines)
        {
            if (line.LineNumber <= 0 || !seenLineNumbers.Add(line.LineNumber))
            {
                throw new InvalidOperationException("Credit note lines must have positive, unique line numbers.");
            }

            var taxSplit = ExtractTaxSplit(line.TaxComponents);
            ValidateCreditNoteLine(note, line, taxSplit);

            rows.Add(GstOutwardLine.Create(
                shopId: shopId,
                gstin: note.Seller.Gstin!,
                sellerTaxRegime: note.Seller.TaxRegime,
                docKind: GstDocumentKind.CreditNote,
                entryKind: GstLedgerEntryKind.Original,
                reversesLineId: null,
                docType: note.Original.DocumentType,
                docSeries: note.SeriesCode,
                docNumber: note.Number,
                docDate: note.BusinessDate,
                returnPeriod: returnPeriod,
                fiscalYearStart: note.FiscalYearStart,
                saleId: null,
                saleReturnId: saleReturnId,
                originalDocNumber: note.Original.Number,
                originalDocDate: note.Original.BusinessDate,
                buyerGstin: note.Buyer.Gstin,
                buyerStateCode: note.Buyer.StateCode,
                buyerRegType: buyerRegType,
                placeOfSupply: note.PlaceOfSupplyStateCode,
                isInterstate: note.IsInterstate,
                reverseCharge: note.ReverseCharge,
                lineNumber: line.LineNumber,
                supplyClass: line.SupplyClass,
                needsClassReview: false,
                hsnSac: line.HsnOrSac,
                uqc: line.Uom,
                quantity: -line.Quantity,
                ratePercent: line.TaxRatePercent,
                taxableValue: -line.TaxableValue,
                igst: -taxSplit.Igst,
                cgst: -taxSplit.Cgst,
                sgstUtgst: -taxSplit.SgstUtgst,
                cess: 0m,
                isUnionTerritoryTax: taxSplit.IsUnionTerritoryTax,
                invoiceValue: -note.Totals.NoteValue,
                snapshotVersion: note.Version));
        }

        return rows;
    }

    private static void ValidateCreditNoteLine(
        IssuedCreditNoteSnapshot note,
        CreditNoteDocumentLine line,
        LineTaxSplit taxSplit)
    {
        if (line.Quantity < 0m
            || line.TaxRatePercent < 0m
            || line.TaxableValue < 0m
            || taxSplit.Igst < 0m
            || taxSplit.Cgst < 0m
            || taxSplit.SgstUtgst < 0m)
        {
            throw new InvalidOperationException("Credit note document line amounts and quantity cannot be negative.");
        }

        if (note.IsInterstate && (taxSplit.Cgst != 0m || taxSplit.SgstUtgst != 0m))
        {
            throw new InvalidOperationException("Interstate credit note lines cannot carry CGST or SGST/UTGST.");
        }

        if (!note.IsInterstate && taxSplit.Igst != 0m)
        {
            throw new InvalidOperationException("Intrastate credit note lines cannot carry IGST.");
        }

        if (line.SupplyClass != GstSupplyClass.Taxable
            && (taxSplit.Igst != 0m || taxSplit.Cgst != 0m || taxSplit.SgstUtgst != 0m || taxSplit.Cess != 0m))
        {
            throw new InvalidOperationException("Non-taxable credit note lines cannot carry GST tax amounts.");
        }
    }

    private static void VerifyCreditNoteTotals(
        IssuedCreditNoteSnapshot note,
        List<GstOutwardLine> lines)
    {
        var projectedTaxable = lines.Sum(row => -row.TaxableValue);
        var expectedTaxable = note.Totals.TaxableValue + note.Totals.ExemptValue;
        if (projectedTaxable != expectedTaxable)
        {
            throw new InvalidOperationException(
                "Projected GST credit-note line taxable values do not equal the document totals.");
        }

        var projectedTax = lines.Sum(row => -(row.Igst + row.Cgst + row.SgstUtgst + row.Cess));
        if (projectedTax != note.Totals.TotalTax)
        {
            throw new InvalidOperationException(
                "Projected GST credit-note line taxes do not equal the document total tax.");
        }
    }

    private static void ValidateCancellableCreditNoteRow(
        GstOutwardLine row,
        Guid expectedShopId,
        Guid? expectedSaleReturnId)
    {
        if (row.DocKind != GstDocumentKind.CreditNote
            || row.EntryKind != GstLedgerEntryKind.Original
            || row.SaleReturnId is null
            || row.ReversesLineId is not null)
        {
            throw new InvalidOperationException("Only original credit-note ledger rows can be cancelled.");
        }

        if (row.ShopId != expectedShopId || row.SaleReturnId != expectedSaleReturnId)
        {
            throw new InvalidOperationException("All cancelled credit-note rows must belong to the same return.");
        }
    }
}

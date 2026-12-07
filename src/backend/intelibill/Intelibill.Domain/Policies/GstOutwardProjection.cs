using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Policies;

/// <summary>
/// Pure projector that turns frozen issued GST documents into append-only <see cref="GstOutwardLine"/> rows.
/// Aggregates call this when attaching a document so the document and its ledger rows save atomically.
/// </summary>
public static partial class GstOutwardProjection
{
    /// <summary>Rows for an issued invoice; empty for a seller without a GSTIN (unregistered receipts).</summary>
    public static IReadOnlyList<GstOutwardLine> ForInvoice(
        Guid shopId,
        Guid saleId,
        IssuedInvoiceSnapshot document,
        GstReturnMonth returnPeriod)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (document.Seller.TaxRegime == TaxRegime.Unregistered)
        {
            return [];
        }

        ValidateInvoiceInputs(shopId, saleId, document, returnPeriod);

        var buyerRegType = ResolveBuyerRegistrationType(document.Buyer);
        var projected = ProjectInvoiceLines(shopId, saleId, document, returnPeriod, buyerRegType);
        VerifyInvoiceTotals(document, projected);

        return projected;
    }

    private static void ValidateInvoiceInputs(
        Guid shopId,
        Guid saleId,
        IssuedInvoiceSnapshot document,
        GstReturnMonth returnPeriod)
    {
        if (shopId == Guid.Empty)
        {
            throw new InvalidOperationException("Shop id is required to project GST outward lines.");
        }

        if (saleId == Guid.Empty)
        {
            throw new InvalidOperationException("Sale id is required to project GST outward lines.");
        }

        if (document.Seller.TaxRegime is not (TaxRegime.Regular or TaxRegime.Composition))
        {
            throw new InvalidOperationException("Only Regular and Composition documents can project GST outward lines.");
        }

        if (string.IsNullOrWhiteSpace(document.Seller.Gstin))
        {
            throw new InvalidOperationException("A GST-registered document must carry a seller GSTIN.");
        }

        if (!returnPeriod.IsValidGstPeriod)
        {
            throw new InvalidOperationException("The return period must be a valid GST month (2017-07 or later).");
        }

        if (document.Lines.Count == 0)
        {
            throw new InvalidOperationException("An issued GST invoice must have at least one line.");
        }

        if (document.Totals.InvoiceTotal < 0m)
        {
            throw new InvalidOperationException("An invoice total cannot be negative.");
        }
    }

    private static GstBuyerRegistrationType ResolveBuyerRegistrationType(InvoiceBuyer buyer) =>
        string.IsNullOrWhiteSpace(buyer.Gstin)
            ? GstBuyerRegistrationType.Unregistered
            : GstBuyerRegistrationType.Regular;

    private static List<GstOutwardLine> ProjectInvoiceLines(
        Guid shopId,
        Guid saleId,
        IssuedInvoiceSnapshot document,
        GstReturnMonth returnPeriod,
        GstBuyerRegistrationType buyerRegType)
    {
        var seenLineNumbers = new HashSet<int>();
        var rows = new List<GstOutwardLine>(document.Lines.Count);

        foreach (var line in document.Lines)
        {
            if (line.LineNumber <= 0 || !seenLineNumbers.Add(line.LineNumber))
            {
                throw new InvalidOperationException("Document lines must have positive, unique line numbers.");
            }

            var taxSplit = ExtractTaxSplit(line.TaxComponents);
            var supplyClass = InvoiceDocumentLines.SupplyClassOf(document, line);
            var needsClassReview = InvoiceDocumentLines.NeedsClassReview(document, line);
            ValidateInvoiceLine(document, line, supplyClass, taxSplit);

            rows.Add(GstOutwardLine.Create(
                shopId: shopId,
                gstin: document.Seller.Gstin!,
                sellerTaxRegime: document.Seller.TaxRegime,
                docKind: GstDocumentKind.Invoice,
                entryKind: GstLedgerEntryKind.Original,
                reversesLineId: null,
                docType: document.DocumentType,
                docSeries: document.SeriesCode,
                docNumber: document.Number,
                docDate: document.BusinessDate,
                returnPeriod: returnPeriod,
                fiscalYearStart: document.FiscalYearStart,
                saleId: saleId,
                saleReturnId: null,
                originalDocNumber: null,
                originalDocDate: null,
                buyerGstin: document.Buyer.Gstin,
                buyerStateCode: document.Buyer.StateCode,
                buyerRegType: buyerRegType,
                placeOfSupply: document.PlaceOfSupplyStateCode,
                isInterstate: document.IsInterstate,
                reverseCharge: document.ReverseCharge,
                lineNumber: line.LineNumber,
                supplyClass: supplyClass,
                needsClassReview: needsClassReview,
                hsnSac: line.HsnOrSac,
                uqc: line.Uom,
                quantity: line.Quantity,
                ratePercent: line.TaxRatePercent,
                taxableValue: line.TaxableValue,
                igst: taxSplit.Igst,
                cgst: taxSplit.Cgst,
                sgstUtgst: taxSplit.SgstUtgst,
                cess: taxSplit.Cess,
                isUnionTerritoryTax: taxSplit.IsUnionTerritoryTax,
                invoiceValue: document.Totals.InvoiceTotal,
                snapshotVersion: document.Version));
        }

        return rows;
    }

    private static LineTaxSplit ExtractTaxSplit(IReadOnlyList<InvoiceTaxComponent> components)
    {
        var igst = 0m;
        var cgst = 0m;
        var sgstUtgst = 0m;
        var cess = 0m;
        var isUnionTerritoryTax = false;

        foreach (var component in components)
        {
            switch (component.Kind)
            {
                case TaxComponentKind.Igst:
                    igst += component.Amount;
                    break;
                case TaxComponentKind.Cgst:
                    cgst += component.Amount;
                    break;
                case TaxComponentKind.Sgst:
                    sgstUtgst += component.Amount;
                    break;
                case TaxComponentKind.Utgst:
                    sgstUtgst += component.Amount;
                    isUnionTerritoryTax = true;
                    break;
                case TaxComponentKind.Cess:
                    cess += component.Amount;
                    break;
                default:
                    throw new InvalidOperationException($"Unsupported tax component kind '{component.Kind}'.");
            }
        }

        if (cess != 0m)
        {
            throw new InvalidOperationException("GST compensation cess is not supported.");
        }

        return new LineTaxSplit(igst, cgst, sgstUtgst, cess, isUnionTerritoryTax);
    }

    private static void ValidateInvoiceLine(
        IssuedInvoiceSnapshot document,
        InvoiceDocumentLine line,
        GstSupplyClass supplyClass,
        LineTaxSplit taxSplit)
    {
        if (line.Quantity < 0m
            || line.TaxRatePercent < 0m
            || line.TaxableValue < 0m
            || taxSplit.Igst < 0m
            || taxSplit.Cgst < 0m
            || taxSplit.SgstUtgst < 0m)
        {
            throw new InvalidOperationException("Invoice ledger line amounts and quantity cannot be negative.");
        }

        if (document.IsInterstate && (taxSplit.Cgst != 0m || taxSplit.SgstUtgst != 0m))
        {
            throw new InvalidOperationException("Interstate invoice lines cannot carry CGST or SGST/UTGST.");
        }

        if (!document.IsInterstate && taxSplit.Igst != 0m)
        {
            throw new InvalidOperationException("Intrastate invoice lines cannot carry IGST.");
        }

        if (supplyClass != GstSupplyClass.Taxable
            && (taxSplit.Igst != 0m || taxSplit.Cgst != 0m || taxSplit.SgstUtgst != 0m || taxSplit.Cess != 0m))
        {
            throw new InvalidOperationException("Non-taxable invoice lines cannot carry GST tax amounts.");
        }
    }

    private static void VerifyInvoiceTotals(
        IssuedInvoiceSnapshot document,
        List<GstOutwardLine> lines)
    {
        var projectedTaxableTotal = lines.Sum(row => row.TaxableValue);
        var expectedTaxableTotal = document.Totals.TaxableValue + document.Totals.ExemptValue;
        if (projectedTaxableTotal != expectedTaxableTotal)
        {
            throw new InvalidOperationException(
                "Projected GST outward line taxable values do not equal the document totals.");
        }

        var projectedTaxTotal = lines.Sum(row => row.Igst + row.Cgst + row.SgstUtgst + row.Cess);
        if (projectedTaxTotal != document.Totals.TotalTax)
        {
            throw new InvalidOperationException(
                "Projected GST outward line taxes do not equal the document total tax.");
        }
    }

    private readonly record struct LineTaxSplit(
        decimal Igst,
        decimal Cgst,
        decimal SgstUtgst,
        decimal Cess,
        bool IsUnionTerritoryTax);
}

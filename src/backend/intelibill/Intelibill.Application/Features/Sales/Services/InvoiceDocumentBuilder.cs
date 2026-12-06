using ErrorOr;
using Intelibill.Application.Common.Errors;
using Errors = Intelibill.Application.Common.Errors.Errors;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Sales.Services;

/// <param name="SellerProfile">The seller identity in force for this document.</param>
/// <param name="Customer">The resolved customer, when the sale has one; its GSTIN makes the supply B2B.</param>
/// <param name="PlaceOfSupplyStateCode">The state the supply is made in; the seller's state (a counter sale) when null.</param>
/// <param name="IssuedAt">When the document was issued.</param>
/// <param name="FiscalYear">The fiscal year its number belongs to.</param>
/// <param name="DocumentUnits">Each goods item's printed unit (UQC) by item id; an item absent from it prints <c>NOS</c>.</param>
public sealed record InvoiceIssueContext(
    InvoiceSellerProfile SellerProfile,
    Customer? Customer,
    string? PlaceOfSupplyStateCode,
    DateTimeOffset IssuedAt,
    FiscalYear FiscalYear,
    IReadOnlyDictionary<Guid, string>? DocumentUnits = null,
    DateOnly? BusinessDate = null,
    IReadOnlyDictionary<Guid, GstSupplyClass>? SupplyClasses = null);

/// <summary>
/// Decides which document a priced sale may be issued as and freezes it. The capability matrix is
/// deliberately narrow: anything it does not recognise is refused rather than issued as a
/// plausible-looking but wrong document. See docs/gst-invoice-capability-matrix.md.
/// </summary>
public static class InvoiceDocumentBuilder
{
    public const string TaxCalculation = "component-split/1";
    public const string GoodsUom = "NOS";
    public const string ServiceUom = "NA";

    /// <summary>Rule 46(e): an unregistered buyer's name, address and state are required at this taxable value.</summary>
    public const decimal UnregisteredBuyerDetailsThreshold = 50_000m;

    private static string GoodsUomOf(InvoiceIssueContext context, SaleItem line) =>
        line.ItemId is { } itemId && context.DocumentUnits?.TryGetValue(itemId, out var unit) == true ? unit : GoodsUom;

    /// <summary>
    /// Builds the document for a priced sale whose number is already allocated, or the reason the
    /// sale cannot be issued. Amounts are taken from the sale as priced, never recomputed.
    /// </summary>
    public static ErrorOr<IssuedInvoiceSnapshot> Build(InvoiceIssueContext context, Sale sale)
    {
        var profile = context.SellerProfile;
        var seller = profile.Seller;
        if (seller.TaxRegime == TaxRegime.NotDeclared)
            return Errors.Invoice.TaxProfileRequired;
        if (seller.TaxRegime == TaxRegime.Regular && profile.EInvoiceStatus == EInvoiceStatus.Required)
            return Errors.Invoice.EInvoiceUnsupported;

        var lines = sale.Items;
        if (!Reconciles(sale))
            return Errors.Invoice.AmountsDoNotReconcile;

        var buyer = BuildBuyer(context.Customer, sale);
        if (buyer is null)
            return Errors.Invoice.BuyerDetailsRequired;

        var resolvedPlace = ResolvePlaceOfSupply(context.PlaceOfSupplyStateCode, seller, buyer, lines);
        if (resolvedPlace.IsError)
            return resolvedPlace.Errors;

        var placeOfSupply = resolvedPlace.Value;
        var isInterstate = !string.Equals(placeOfSupply.Code, seller.StateCode, StringComparison.Ordinal);
        var collectsTax = lines.Any(line => line.TaxAmount != 0m || line.TaxRatePercent != 0m);

        var supplyClassCheck = InvoiceSupplyClassRules.Check(seller, lines, context.SupplyClasses);
        if (supplyClassCheck.IsError)
            return supplyClassCheck.Errors;

        var classification = ClassifyDocument(profile, buyer, sale, isInterstate, collectsTax, context.SupplyClasses);
        if (classification.IsError)
            return classification.Errors;

        var documentLines = BuildDocumentLines(
            context,
            seller,
            lines,
            isInterstate,
            placeOfSupply.IsUnionTerritoryWithoutLegislature);
        var totals = BuildTotals(documentLines, sale);

        return new IssuedInvoiceSnapshot(
            IssuedInvoiceSnapshot.CurrentVersion,
            classification.Value.DocumentType,
            context.IssuedAt,
            context.BusinessDate ?? BusinessCalendar.DateOf(context.IssuedAt),
            context.FiscalYear.StartYear,
            profile.SeriesCode,
            sale.InvoiceNumber,
            seller,
            buyer,
            placeOfSupply.Code,
            placeOfSupply.Name,
            isInterstate,
            ReverseCharge: false,
            documentLines,
            totals,
            classification.Value.Declarations,
            InvoiceSignatureMode.AuthorisedSignatory,
            TaxCalculation);
    }

    /// <summary>Picks the document type and its mandatory declarations from the seller's tax regime.</summary>
    private static ErrorOr<DocumentClassification> ClassifyDocument(
        InvoiceSellerProfile profile,
        InvoiceBuyer buyer,
        Sale sale,
        bool isInterstate,
        bool collectsTax,
        IReadOnlyDictionary<Guid, GstSupplyClass>? supplyClasses)
    {
        var lines = sale.Items;
        InvoiceDocumentType documentType;
        var declarations = new List<InvoiceDeclaration>();
        switch (profile.Seller.TaxRegime)
        {
            case TaxRegime.Composition:
                if (collectsTax)
                    return Errors.Invoice.CompositionCannotCollectTax.WithAffectedLines(TaxedLinesOf(lines));
                if (isInterstate)
                    return Errors.Invoice.CompositionInterstateUnsupported;
                documentType = InvoiceDocumentType.BillOfSupply;
                declarations.Add(InvoiceDeclaration.CompositionTaxablePerson);
                break;

            case TaxRegime.Unregistered:
                if (collectsTax)
                    return Errors.Invoice.UnregisteredCannotCollectTax.WithAffectedLines(TaxedLinesOf(lines));
                documentType = InvoiceDocumentType.Receipt;
                declarations.Add(InvoiceDeclaration.NotRegisteredUnderGst);
                break;

            case TaxRegime.Regular:
                var taxableLines = lines.Count(line => line.TaxRatePercent > 0m);
                documentType = taxableLines == lines.Count
                    ? InvoiceDocumentType.TaxInvoice
                    : taxableLines == 0 ? InvoiceDocumentType.BillOfSupply : InvoiceDocumentType.InvoiceCumBillOfSupply;

                // Rule 46A allows one invoice-cum-bill only to an unregistered recipient; a
                // registered one needs a tax invoice and a separate bill of supply.
                if (documentType == InvoiceDocumentType.InvoiceCumBillOfSupply && buyer.IsRegistered)
                    return Errors.Invoice.MixedSupplyToRegisteredBuyer;

                var regularCheck = InvoiceRegularParticulars.Check(profile, documentType, buyer, sale, supplyClasses);
                if (regularCheck.IsError)
                    return regularCheck.Errors;
                if (profile.EInvoiceStatus == EInvoiceStatus.Exempt)
                    declarations.Add(InvoiceDeclaration.EInvoiceExemption);
                break;

            default:
                return Errors.Invoice.TaxProfileRequired;
        }

        return new DocumentClassification(documentType, declarations);
    }

    private static List<AffectedSaleLine> TaxedLinesOf(IReadOnlyList<SaleItem> lines)
    {
        var taxed = new List<AffectedSaleLine>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.TaxAmount != 0m || line.TaxRatePercent != 0m)
                taxed.Add(new AffectedSaleLine(i + 1, line.LineName, line.LineCode));
        }

        return taxed;
    }

    private static List<InvoiceDocumentLine> BuildDocumentLines(
        InvoiceIssueContext context,
        InvoiceSeller seller,
        IReadOnlyList<SaleItem> lines,
        bool isInterstate,
        bool unionTerritoryTax)
    {
        var documentLines = new List<InvoiceDocumentLine>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var supplyClass = InvoiceSupplyClassRules.ResolveFor(line, context.SupplyClasses);
            var isExempt = seller.TaxRegime == TaxRegime.Regular && supplyClass != GstSupplyClass.Taxable;
            var components = seller.TaxRegime == TaxRegime.Regular && !isExempt
                ? SplitTax(line.TaxableAmount, line.TaxRatePercent, line.TaxAmount, isInterstate, unionTerritoryTax)
                : [];

            documentLines.Add(new InvoiceDocumentLine(
                i + 1,
                line.LineName,
                line.HsnCode,
                line.LineType == SaleLineType.Goods ? GoodsUomOf(context, line) : ServiceUom,
                line.Quantity,
                line.SalesPrice,
                line.ItemDiscountAmount + line.SaleDiscountAmount,
                line.TaxableAmount,
                line.TaxRatePercent,
                isExempt,
                components,
                line.TotalAmount,
                supplyClass,
                line.Id));
        }

        return documentLines;
    }

    private static InvoiceDocumentTotals BuildTotals(List<InvoiceDocumentLine> documentLines, Sale sale)
    {
        return new InvoiceDocumentTotals(
            documentLines.Where(l => !l.IsExempt).Sum(l => l.TaxableValue),
            documentLines.Where(l => l.IsExempt).Sum(l => l.TaxableValue),
            documentLines
                .SelectMany(l => l.TaxComponents)
                .GroupBy(c => (c.Kind, c.RatePercent))
                .OrderBy(g => g.Key.Kind)
                .ThenBy(g => g.Key.RatePercent)
                .Select(g => new InvoiceTaxComponent(g.Key.Kind, g.Key.RatePercent, g.Sum(c => c.TaxableBase), g.Sum(c => c.Amount)))
                .ToList(),
            sale.TotalTaxAmount,
            RoundingAdjustment: 0m,
            sale.TotalAmount);
    }

    /// <summary>
    /// <c>component-split/1</c>: intrastate tax splits into equal-rate central and state (or UT)
    /// halves, the odd paisa going to CGST; interstate tax is IGST at the full rate.
    /// </summary>
    internal static IReadOnlyList<InvoiceTaxComponent> SplitTax(
        decimal taxableValue,
        decimal ratePercent,
        decimal taxAmount,
        bool isInterstate,
        bool unionTerritoryTax)
    {
        if (isInterstate)
            return [new InvoiceTaxComponent(TaxComponentKind.Igst, ratePercent, taxableValue, taxAmount)];

        var halfRate = ratePercent / 2m;
        var central = decimal.Round(taxAmount / 2m, 2, MidpointRounding.AwayFromZero);
        return
        [
            new InvoiceTaxComponent(TaxComponentKind.Cgst, halfRate, taxableValue, central),
            new InvoiceTaxComponent(unionTerritoryTax ? TaxComponentKind.Utgst : TaxComponentKind.Sgst, halfRate, taxableValue, taxAmount - central),
        ];
    }

    /// <summary>
    /// The place of supply when the cashier did not state one. Goods handed over at the counter are
    /// supplied where they are delivered, the seller's state (IGST Act s.10(1)(c)); services go to
    /// the recipient's recorded location, or the seller's when none is on record (s.12(2)). A sale
    /// holding both whose places differ has no single place of supply and must state one.
    /// </summary>
    private static ErrorOr<GstStateCodes.GstState> ResolvePlaceOfSupply(
        string? statedStateCode,
        InvoiceSeller seller,
        InvoiceBuyer buyer,
        IReadOnlyList<SaleItem> lines)
    {
        if (statedStateCode is not null)
            return GstStateCodes.Find(statedStateCode) is { } stated ? stated : Errors.Invoice.PlaceOfSupplyInvalid;

        var hasServices = lines.Any(line => line.LineType == SaleLineType.Service);
        var hasGoods = lines.Any(line => line.LineType != SaleLineType.Service);
        var servicesStateCode = buyer.StateCode ?? seller.StateCode;
        if (hasServices && hasGoods && !string.Equals(servicesStateCode, seller.StateCode, StringComparison.Ordinal))
            return Errors.Invoice.PlaceOfSupplyRequired;

        return GstStateCodes.Find(hasServices ? servicesStateCode : seller.StateCode) is { } place
            ? place
            : Errors.Invoice.PlaceOfSupplyInvalid;
    }

    private static bool Reconciles(Sale sale) =>
        sale.Items.All(line => line.TotalAmount == line.TaxableAmount + line.TaxAmount)
        && sale.Items.Sum(line => line.TaxAmount) == sale.TotalTaxAmount
        && sale.Items.Sum(line => line.TotalAmount) == sale.TotalAmount;

    /// <summary>The buyer as recorded; null when the customer's GSTIN is unusable.</summary>
    private static InvoiceBuyer? BuildBuyer(Customer? customer, Sale sale)
    {
        var gstin = Gstin.Normalize(customer?.Gstin);
        if (gstin is not null && !Gstin.IsValid(gstin))
            return null;

        var state = GstStateCodes.Find(customer?.StateCode ?? (gstin is null ? null : Gstin.StateCodeOf(gstin)));
        return new InvoiceBuyer(
            customer?.Name ?? sale.CustomerName,
            customer?.PhoneNumber ?? sale.CustomerPhone,
            customer?.Address,
            gstin,
            state?.Code,
            state?.Name);
    }

    private sealed record DocumentClassification(
        InvoiceDocumentType DocumentType,
        List<InvoiceDeclaration> Declarations);
}

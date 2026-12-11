using Intelibill.Application.Common.Gst;
using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Sales.Services.CreditNotes;

public sealed record CreditNoteIssueContext(
    string SeriesCode,
    string Number,
    DateTimeOffset IssuedAt,
    DateOnly BusinessDate,
    FiscalYear FiscalYear,
    CreditNoteReason Reason = CreditNoteReason.SalesReturn);

/// <summary>
/// Pure builder that produces a frozen <see cref="IssuedCreditNoteSnapshot"/> from an issued Regular
/// invoice snapshot and a posted <see cref="SaleReturn"/>. All amounts are positive; ledger sign is
/// applied by <c>GstOutwardProjection</c>.
/// </summary>
public static class CreditNoteDocumentBuilder
{
#pragma warning disable CA1062 // An explicit null guard on sale would change exception behavior.
    public static bool WillIssue(Sale sale, IReadOnlyList<ReturnLineAccounting> classifiedLines) =>
        sale.InvoiceDocument is { Seller.TaxRegime: TaxRegime.Regular }
        && classifiedLines.Any(line => line.TaxableAmount > 0m || line.TaxAmount > 0m);
#pragma warning restore CA1062

    public static ErrorOr<IssuedCreditNoteSnapshot?> Build(
        CreditNoteIssueContext context,
        Sale sale,
        SaleReturn saleReturn)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(sale);
        ArgumentNullException.ThrowIfNull(saleReturn);

        var original = sale.InvoiceDocument;
        if (original is null || original.Seller.TaxRegime != TaxRegime.Regular)
        {
            return (IssuedCreditNoteSnapshot?)null;
        }

        var taxableAdjustment = saleReturn.AdjustmentTaxableAmount ?? 0m;
        var taxAdjustment = saleReturn.AdjustmentTaxAmount ?? 0m;
        if (taxableAdjustment + taxAdjustment <= 0m)
        {
            return (IssuedCreditNoteSnapshot?)null;
        }

        var resolvedLines = ResolveLines(original, sale, saleReturn);
        if (resolvedLines.IsError)
        {
            return resolvedLines.Errors;
        }

        var noteLines = resolvedLines.Value;
        if (noteLines.Count == 0)
        {
            return (IssuedCreditNoteSnapshot?)null;
        }

        var totals = BuildTotals(noteLines);
        var originalRef = new OriginalInvoiceReference(
            original.Number,
            original.BusinessDate,
            original.DocumentType,
            original.FiscalYearStart,
            original.Totals.InvoiceTotal);

        return new IssuedCreditNoteSnapshot(
            IssuedCreditNoteSnapshot.CurrentVersion,
            DocumentNature.CreditNote,
            context.IssuedAt,
            context.BusinessDate,
            context.FiscalYear.StartYear,
            context.SeriesCode,
            context.Number,
            original.Seller,
            original.Buyer,
            original.PlaceOfSupplyStateCode,
            original.PlaceOfSupplyStateName,
            original.IsInterstate,
            original.ReverseCharge,
            originalRef,
            context.Reason,
            noteLines,
            totals,
            InvoiceDocumentBuilder.TaxCalculation);
    }

    private static ErrorOr<List<CreditNoteDocumentLine>> ResolveLines(
        IssuedInvoiceSnapshot original,
        Sale sale,
        SaleReturn saleReturn)
    {
        var unionTerritoryTax =
            GstStateCodes.Find(original.PlaceOfSupplyStateCode)?.IsUnionTerritoryWithoutLegislature == true;
        var lineBySaleItemId = BuildSaleItemIndex(original);
        var saleItemPosition = BuildSaleItemPositionIndex(sale);
        var lineByNumber = original.Lines.ToDictionary(line => line.LineNumber);

        var result = new List<CreditNoteDocumentLine>(saleReturn.Items.Count);
        var nextLineNumber = 1;
        foreach (var returnItem in saleReturn.Items)
        {
            var taxable = returnItem.AdjustmentTaxableAmount ?? 0m;
            var tax = returnItem.AdjustmentTaxAmount ?? 0m;
            if (taxable <= 0m && tax <= 0m)
            {
                continue;
            }

            var originalLine = FindOriginalLine(returnItem.SaleItemId, lineBySaleItemId, saleItemPosition, lineByNumber);
            if (originalLine is null)
            {
                return Domain.Common.Errors.Sale.CreditNoteDoesNotMatchReturn;
            }

            result.Add(BuildLine(
                nextLineNumber++,
                original,
                originalLine,
                returnItem,
                (taxable, tax),
                unionTerritoryTax));
        }

        return result;
    }

    private static Dictionary<Guid, InvoiceDocumentLine> BuildSaleItemIndex(IssuedInvoiceSnapshot original)
    {
        var index = new Dictionary<Guid, InvoiceDocumentLine>();
        foreach (var line in original.Lines)
        {
            if (line.SaleItemId is { } saleItemId)
            {
                index[saleItemId] = line;
            }
        }

        return index;
    }

    private static Dictionary<Guid, int> BuildSaleItemPositionIndex(Sale sale)
    {
        var index = new Dictionary<Guid, int>(sale.Items.Count);
        for (var i = 0; i < sale.Items.Count; i++)
        {
            index[sale.Items[i].Id] = i + 1;
        }

        return index;
    }

    private static InvoiceDocumentLine? FindOriginalLine(
        Guid saleItemId,
        Dictionary<Guid, InvoiceDocumentLine> lineBySaleItemId,
        Dictionary<Guid, int> saleItemPosition,
        Dictionary<int, InvoiceDocumentLine> lineByNumber)
    {
        if (lineBySaleItemId.TryGetValue(saleItemId, out var matched))
        {
            return matched;
        }

        // Pre-v3 snapshots did not record SaleItemId; fall back to the 1-based position in sale.Items.
        return saleItemPosition.TryGetValue(saleItemId, out var lineNumber)
            && lineByNumber.TryGetValue(lineNumber, out var positional)
            ? positional
            : null;
    }

    private static CreditNoteDocumentLine BuildLine(
        int lineNumber,
        IssuedInvoiceSnapshot original,
        InvoiceDocumentLine originalLine,
        SaleReturnItem returnItem,
        (decimal TaxableValue, decimal TaxAmount) tax,
        bool unionTerritoryTax)
    {
        var (taxableValue, taxAmount) = tax;

        var supplyClass = InvoiceDocumentLines.SupplyClassOf(original, originalLine);
        var components = supplyClass == GstSupplyClass.Taxable && originalLine.TaxRatePercent > 0m && taxAmount > 0m
            ? GstComponentSplitter.SplitTax(
                taxableValue,
                originalLine.TaxRatePercent,
                taxAmount,
                original.IsInterstate,
                unionTerritoryTax)
            : [];

        return new CreditNoteDocumentLine(
            lineNumber,
            originalLine.LineNumber,
            returnItem.SaleItemId,
            originalLine.Description,
            originalLine.HsnOrSac,
            originalLine.Uom,
            returnItem.Quantity,
            taxableValue,
            originalLine.TaxRatePercent,
            supplyClass,
            components,
            taxableValue + taxAmount);
    }

    private static CreditNoteTotals BuildTotals(List<CreditNoteDocumentLine> lines)
    {
        var taxableValue = lines
            .Where(line => line.SupplyClass == GstSupplyClass.Taxable)
            .Sum(line => line.TaxableValue);
        var exemptValue = lines
            .Where(line => line.SupplyClass != GstSupplyClass.Taxable)
            .Sum(line => line.TaxableValue);
        var components = lines
            .SelectMany(line => line.TaxComponents)
            .GroupBy(component => (component.Kind, component.RatePercent))
            .OrderBy(group => group.Key.Kind)
            .ThenBy(group => group.Key.RatePercent)
            .Select(group => new InvoiceTaxComponent(
                group.Key.Kind,
                group.Key.RatePercent,
                group.Sum(component => component.TaxableBase),
                group.Sum(component => component.Amount)))
            .ToList();
        var totalTax = components.Sum(component => component.Amount);

        return new CreditNoteTotals(
            taxableValue,
            exemptValue,
            components,
            totalTax,
            taxableValue + exemptValue + totalTax);
    }
}

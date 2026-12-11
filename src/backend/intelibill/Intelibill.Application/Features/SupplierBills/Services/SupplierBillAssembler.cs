using ErrorOr;
using Intelibill.Application.Common.Gst;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using BillErrors = Intelibill.Domain.Common.Errors.SupplierBill;

namespace Intelibill.Application.Features.SupplierBills.Services;

internal static class SupplierBillAssembler
{
#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public static ErrorOr<SupplierBillDraft> Assemble(
        SupplierBillRequest request,
        Shop shop,
        Supplier supplier,
        SupplierBill? original,
        DateOnly bookingDate,
        SupplierBillPayableEffect payableEffect,
        IReadOnlyList<PurchaseReceiptValue>? lots = null)
#pragma warning restore IB1004
    {
        if (string.IsNullOrWhiteSpace(shop.StateCode))
        {
            return BillErrors.PlaceOfSupplyInvalid;
        }

        if (request.Lines is not { Count: > 0 and <= 200 })
        {
            return BillErrors.LinesInvalid;
        }

        var source = request.Lines.Any(line => line.ReceiptValueId.HasValue)
            ? SupplierBillSource.ReceiptLots
            : SupplierBillSource.Standalone;
        var placeOfSupply = string.IsNullOrWhiteSpace(request.PlaceOfSupplyStateCode)
            ? original?.PlaceOfSupplyStateCode ?? shop.StateCode
            : request.PlaceOfSupplyStateCode.Trim();
        var input = new SupplierBillInput(
            request.DocumentType,
            source,
            request.SupplierDocumentNumber,
            request.SupplierDocumentDate,
            bookingDate,
            GstReturnMonth.Of(bookingDate),
            shop.TaxRegime,
            shop.GstNumber,
            shop.StateCode,
            placeOfSupply,
            request.ReverseCharge,
            request.RoundOff,
            request.DocumentTotal,
            request.Notes,
            payableEffect,
            ExternalSelfInvoiceNumber: request.ExternalSelfInvoiceNumber,
            ExternalSelfInvoiceDate: request.ExternalSelfInvoiceDate);

        var supplierState = original is null ? supplier.StateCode : original.SupplierStateCode;
        var interstate = supplierState is not null && supplierState != placeOfSupply;
        var utgst = GstStateCodes.Find(placeOfSupply)?.IsUnionTerritoryWithoutLegislature == true;
        var lotItemIds = lots is { Count: > 0 } ? lots.ToDictionary(lot => lot.Id, lot => lot.ItemId) : null;
        var lines = new List<SupplierBillLineInput>(request.Lines.Count);
        foreach (var line in request.Lines)
        {
            var assembled = AssembleLine(line, interstate, utgst, lotItemIds);
            if (assembled.IsError)
            {
                return assembled.Errors;
            }

            lines.Add(assembled.Value);
        }

        var total = lines.Sum(line => line.TaxableValue + (request.ReverseCharge ? 0m : Total(line.Tax))) + request.RoundOff;
        return new SupplierBillDraft(input, lines, total);
    }

    private static ErrorOr<SupplierBillLineInput> AssembleLine(
        SupplierBillLineRequest line,
        bool interstate,
        bool utgst,
        IReadOnlyDictionary<Guid, Guid>? lotItemIds)
    {
        // Bound operands before multiplication. The domain checks the final numeric precision and supported rates.
        if (line.TaxableValue is < 0 or > 999_999_999_999.99m)
        {
            return BillErrors.LineInvalid;
        }

        if (line.RatePercent is < 0 or > 100 || line.CessRatePercent is < 0 or > 999.99m)
        {
            return BillErrors.RateInvalid;
        }

        var computed = RoundTax(line.TaxableValue, line.RatePercent);
        if (line.TaxOverride is { } entered && (entered < 0m || entered > computed + 1m || entered < computed - 1m))
        {
            return BillErrors.TaxOverrideOutOfTolerance;
        }

        var tax = GstComponentSplitter.SplitTax(line.TaxableValue, line.RatePercent, line.TaxOverride ?? computed, interstate, utgst);
        return new SupplierBillLineInput(
            line.ReceiptValueId,
            ResolveItemId(line, lotItemIds),
            line.ServiceId,
            line.Description,
            line.HsnSac,
            line.Uqc,
            line.Quantity,
            line.SupplyClass,
            line.TaxableValue,
            line.RatePercent,
            line.CessRatePercent,
            new GstInwardTaxAmounts(
                interstate ? tax[0].Amount : 0m,
                interstate ? 0m : tax[0].Amount,
                interstate ? 0m : tax[1].Amount,
                RoundTax(line.TaxableValue, line.CessRatePercent)),
            line.ItcEligibility,
            line.ItcNature);
    }

    private static Guid? ResolveItemId(SupplierBillLineRequest line, IReadOnlyDictionary<Guid, Guid>? lotItemIds)
    {
        if (line.ItemId.HasValue || line.ReceiptValueId is not { } receiptId || lotItemIds is null)
        {
            return line.ItemId;
        }

        return lotItemIds.TryGetValue(receiptId, out var lotItemId) ? lotItemId : null;
    }

    private static decimal RoundTax(decimal taxable, decimal rate) =>
        decimal.Round(taxable * rate / 100m, 2, MidpointRounding.AwayFromZero);

    private static decimal Total(GstInwardTaxAmounts tax) => tax.Igst + tax.Cgst + tax.SgstUtgst + tax.Cess;
}

internal sealed record SupplierBillDraft(
    SupplierBillInput Input, IReadOnlyList<SupplierBillLineInput> Lines, decimal ComputedDocumentTotal);

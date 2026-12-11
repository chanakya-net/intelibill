using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Policies;

public static class GstInwardLineProjector
{
#pragma warning disable CA1062 // An explicit null guard on bill would change exception behavior.
    public static IReadOnlyList<GstInwardLine> ForSupplierBill(SupplierBill bill)
    {
        var sign = bill.DocumentType is SupplierBillDocumentType.CreditNote ? -1m : 1m;
        return bill.Lines.Select(line => ForSupplierBillLine(bill, line, sign)).ToArray();
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on detail would change exception behavior.
    public static GstInwardLine ForExpense(ExpenseGstDetail detail)
    {
        var itc = detail.ItcEligibility is ItcEligibility.Eligible
            ? new GstInwardTaxAmounts(detail.Igst, detail.Cgst, detail.SgstUtgst, detail.Cess)
            : default;
        return new GstInwardLine(detail.CreatedAt)
        {
            ShopId = detail.ShopId,
            RecipientGstin = detail.RecipientGstin,
            RecipientStateCode = detail.RecipientStateCode,
            RecipientTaxRegime = detail.RecipientTaxRegime,
            DocSource = GstInwardDocSource.Expense,
            DocKind = SupplierBillDocumentType.Invoice,
            ExpenseId = detail.ExpenseId,
            SupplierId = detail.SupplierId,
            SupplierGstin = detail.SupplierGstin,
            SupplierLegalName = detail.SupplierName,
            SupplierStateCode = detail.SupplierStateCode,
            SupplierRegType = detail.SupplierRegistrationType,
            DocNumber = detail.BillNumber,
            DocNumberKey = detail.BillNumberKey,
            DocDate = detail.BillDate,
            BookingDate = detail.BookingDate,
            ReturnPeriod = detail.ReturnPeriod,
            FiscalYearStart = detail.FiscalYearStart,
            PlaceOfSupply = detail.PlaceOfSupplyStateCode,
            IsInterstate = detail.IsInterstate,
            IsUtgst = detail.IsUtgst,
            ReverseCharge = detail.ReverseCharge,
            ExternalSelfInvoiceNumber = detail.ExternalSelfInvoiceNumber,
            ExternalSelfInvoiceDate = detail.ExternalSelfInvoiceDate,
            SupplyClass = detail.SupplyClass,
            HsnSac = detail.HsnSac,
            RatePercent = detail.RatePercent,
            CessRatePercent = detail.CessRatePercent,
            TaxableValue = detail.TaxableValue,
            Igst = detail.Igst,
            Cgst = detail.Cgst,
            SgstUtgst = detail.SgstUtgst,
            Cess = detail.Cess,
            DocumentValue = detail.DocumentValue,
            ItcEligibility = detail.ItcEligibility,
            ItcNature = detail.ItcNature,
            ItcIgst = itc.Igst,
            ItcCgst = itc.Cgst,
            ItcSgstUtgst = itc.SgstUtgst,
            ItcCess = itc.Cess,
            CreatedBy = detail.CreatedBy,
        };
    }
#pragma warning restore CA1062

    public static IReadOnlyList<GstInwardLine> ForReversal(
        IReadOnlyList<GstInwardLine> originals,
        DateOnly bookingDate,
        GstReturnMonth returnMonth,
        Guid actor,
        DateTimeOffset at)
    {
        if (originals.Any(line => line.EntryKind is not GstProjectionEntryKind.Original))
        {
            throw new ArgumentException("A reversal requires original inward lines.", nameof(originals));
        }

        return originals.Select(line => Reverse(line, bookingDate, returnMonth, actor, at)).ToArray();
    }

    private static GstInwardLine ForSupplierBillLine(SupplierBill bill, SupplierBillLine line, decimal sign) =>
        new(bill.CreatedAt)
        {
            ShopId = bill.ShopId,
            RecipientGstin = bill.RecipientGstin,
            RecipientStateCode = bill.RecipientStateCode,
            RecipientTaxRegime = bill.RecipientTaxRegime,
            DocSource = GstInwardDocSource.SupplierBill,
            DocKind = bill.DocumentType,
            SupplierBillId = bill.Id,
            SupplierBillLineId = line.Id,
            SupplierId = bill.SupplierId,
            SupplierGstin = bill.SupplierGstin,
            SupplierLegalName = bill.SupplierLegalName,
            SupplierStateCode = bill.SupplierStateCode,
            SupplierRegType = bill.SupplierRegistrationType,
            DocNumber = bill.SupplierDocumentNumber,
            DocNumberKey = bill.SupplierDocumentNumberKey,
            DocDate = bill.SupplierDocumentDate,
            OriginalDocNumber = bill.OriginalDocumentNumber,
            OriginalDocDate = bill.OriginalDocumentDate,
            BookingDate = bill.BookingDate,
            ReturnPeriod = bill.ReturnPeriod,
            FiscalYearStart = bill.FiscalYearStart,
            PlaceOfSupply = bill.PlaceOfSupplyStateCode,
            IsInterstate = bill.IsInterstate,
            IsUtgst = line.IsUtgst,
            ReverseCharge = bill.ReverseCharge,
            ExternalSelfInvoiceNumber = bill.ExternalSelfInvoiceNumber,
            ExternalSelfInvoiceDate = bill.ExternalSelfInvoiceDate,
            SupplyClass = line.SupplyClass,
            HsnSac = line.HsnSac,
            Uqc = line.Uqc,
            Quantity = line.Quantity * sign,
            RatePercent = line.RatePercent,
            CessRatePercent = line.CessRatePercent,
            TaxableValue = line.TaxableValue * sign,
            Igst = line.Igst * sign,
            Cgst = line.Cgst * sign,
            SgstUtgst = line.SgstUtgst * sign,
            Cess = line.Cess * sign,
            DocumentValue = bill.DocumentTotal * sign,
            ItcEligibility = line.ItcEligibility,
            ItcNature = line.ItcNature,
            ItcIgst = line.ItcIgst * sign,
            ItcCgst = line.ItcCgst * sign,
            ItcSgstUtgst = line.ItcSgstUtgst * sign,
            ItcCess = line.ItcCess * sign,
            CreatedBy = bill.CreatedBy,
        };

    private static GstInwardLine Reverse(
        GstInwardLine original,
        DateOnly bookingDate,
        GstReturnMonth returnMonth,
        Guid actor,
        DateTimeOffset at) =>
        new(at)
        {
            ShopId = original.ShopId,
            RecipientGstin = original.RecipientGstin,
            RecipientStateCode = original.RecipientStateCode,
            RecipientTaxRegime = original.RecipientTaxRegime,
            DocSource = original.DocSource,
            DocKind = original.DocKind,
            EntryKind = GstProjectionEntryKind.Reversal,
            SupplierBillId = original.SupplierBillId,
            SupplierBillLineId = original.SupplierBillLineId,
            ExpenseId = original.ExpenseId,
            ReversesLineId = original.Id,
            SupplierId = original.SupplierId,
            SupplierGstin = original.SupplierGstin,
            SupplierLegalName = original.SupplierLegalName,
            SupplierStateCode = original.SupplierStateCode,
            SupplierRegType = original.SupplierRegType,
            DocNumber = original.DocNumber,
            DocNumberKey = original.DocNumberKey,
            DocDate = original.DocDate,
            OriginalDocNumber = original.OriginalDocNumber,
            OriginalDocDate = original.OriginalDocDate,
            BookingDate = bookingDate,
            ReturnPeriod = returnMonth.Value,
            FiscalYearStart = original.FiscalYearStart,
            PlaceOfSupply = original.PlaceOfSupply,
            IsInterstate = original.IsInterstate,
            IsUtgst = original.IsUtgst,
            ReverseCharge = original.ReverseCharge,
            ExternalSelfInvoiceNumber = original.ExternalSelfInvoiceNumber,
            ExternalSelfInvoiceDate = original.ExternalSelfInvoiceDate,
            SupplyClass = original.SupplyClass,
            HsnSac = original.HsnSac,
            Uqc = original.Uqc,
            Quantity = -original.Quantity,
            RatePercent = original.RatePercent,
            CessRatePercent = original.CessRatePercent,
            TaxableValue = -original.TaxableValue,
            Igst = -original.Igst,
            Cgst = -original.Cgst,
            SgstUtgst = -original.SgstUtgst,
            Cess = -original.Cess,
            DocumentValue = -original.DocumentValue,
            ItcEligibility = original.ItcEligibility,
            ItcNature = original.ItcNature,
            ItcIgst = -original.ItcIgst,
            ItcCgst = -original.ItcCgst,
            ItcSgstUtgst = -original.ItcSgstUtgst,
            ItcCess = -original.ItcCess,
            CreatedBy = actor,
        };
}

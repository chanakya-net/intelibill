using ErrorOr;
using Intelibill.Application.Common.Gst;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.SupplierReturns.Services;

public sealed class SupplierReturnDebitNotes(
    IInvoiceNumberAllocator numbers,
    ISupplierBillRepository bills,
    IItemRepository items)
{
    private const string InternalSeriesCode = "@PDN";

    internal async Task<ErrorOr<Success>> IssueAsync(
        SupplierReturn shipment, Shop shop, Supplier supplier, IReadOnlyList<PurchaseReceiptValue> receipts, CancellationToken ct)
    {
        var originals = await bills.GetDetailsAsync(
            shop.Id, receipts.Select(receipt => receipt.SupplierBillId).OfType<Guid>().Distinct().ToArray(), ct);
        var billsById = originals.ToDictionary(bill => bill.Id);
        var receiptsById = receipts.ToDictionary(receipt => receipt.Id);
        var stockItems = await items.GetByIdsAsync(shop.Id, shipment.Lines.Select(line => line.ItemId).Distinct().ToArray(), ct);
        var hsnByItem = stockItems.ToDictionary(item => item.Id, item => item.HsnCode);
        var lines = shipment.Lines.OrderBy(line => line.ReceiptValueId).Select(line =>
        {
            var original = receiptsById[line.ReceiptValueId].SupplierBillId is { } billId ? billsById.GetValueOrDefault(billId) : null;
            return ProjectLine(line, original, hsnByItem.GetValueOrDefault(line.ItemId));
        }).ToArray();

        var series = new InvoiceSeriesKey(
            shop.Id,
            $"purchase:{shop.Id:D}",
            InternalSeriesCode,
            FiscalYear.ForBusinessDate(shipment.BusinessDate),
            DocumentNature.DebitNote);
        var number = await numbers.AllocateAsync(series, ct);
        if (number.IsError)
        {
            return number.Errors;
        }

        return shipment.AttachDebitNote(new IssuedPurchaseDebitNoteSnapshot(
            IssuedPurchaseDebitNoteSnapshot.CurrentVersion,
            number.Value,
            shipment.BusinessDate,
            shop.Name,
            shop.GstNumber,
            shop.StateCode,
            shop.TaxRegime,
            supplier.LegalName ?? supplier.Name,
            supplier.Gstin,
            supplier.StateCode,
            supplier.RegistrationType,
            shipment.Reason,
            lines,
            lines.Sum(line => line.Total)));
    }

    internal static PurchaseDebitNoteLine ProjectLine(SupplierReturnLine shipment, SupplierBill? original, string? hsn)
    {
        var billed = original?.Lines.SingleOrDefault(line => line.ReceiptValueId == shipment.ReceiptValueId);
        if (original is null || billed is null)
        {
            return new PurchaseDebitNoteLine(
                shipment.Id, shipment.ReceiptValueId, shipment.ItemName, hsn, shipment.Uqc, shipment.Quantity,
                null, null, null, shipment.ProposedCreditAmount, 0m, 0m, 0m, 0m, 0m, 0m, shipment.ProposedCreditAmount, false);
        }

        var ratio = shipment.Quantity / billed.Quantity;
        var taxable = Round(ratio * billed.TaxableValue);
        var tax = Round(ratio * (billed.Igst + billed.Cgst + billed.SgstUtgst));
        var cess = Round(ratio * billed.Cess);
        var components = GstComponentSplitter.SplitTax(taxable, billed.RatePercent, tax, original.IsInterstate, billed.IsUtgst);
        return new PurchaseDebitNoteLine(
            shipment.Id,
            shipment.ReceiptValueId,
            billed.Description,
            billed.HsnSac,
            billed.Uqc,
            shipment.Quantity,
            original.Id,
            original.SupplierDocumentNumber,
            original.SupplierDocumentDate,
            taxable,
            billed.RatePercent,
            billed.CessRatePercent,
            original.IsInterstate ? components[0].Amount : 0m,
            original.IsInterstate ? 0m : components[0].Amount,
            original.IsInterstate ? 0m : components[1].Amount,
            cess,
            taxable + (original.ReverseCharge ? 0m : tax + cess),
            original.ReverseCharge);
    }

    private static decimal Round(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
}

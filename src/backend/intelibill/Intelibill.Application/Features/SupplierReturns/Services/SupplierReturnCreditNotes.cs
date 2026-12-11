using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Gst;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Features.SupplierBills.Services;
using Intelibill.Application.Features.SupplierReturns.DTOs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using BillErrors = Intelibill.Domain.Common.Errors.SupplierBill;

namespace Intelibill.Application.Features.SupplierReturns.Services;

public sealed class SupplierReturnCreditNotes(
    ISupplierBillRepository bills,
    ISupplierRepository suppliers,
    ISupplierBillLock locks,
    SupplierBillPoster poster)
{
    internal async Task<ErrorOr<PostedCreditNotes>> StageAsync(
        SupplierReturn shipment,
        ReturnCreditSource source,
        ReturnCreditTerms terms,
        SupplierReturnCredit credit,
        InwardGstReporting reporting,
        CancellationToken ct)
    {
        var (shop, receipts) = source;
        var inputs = terms.Notes;
        var grouped = GroupByBill(shipment, receipts, inputs);
        if (grouped.IsError)
        {
            return grouped.Errors;
        }

        var groups = grouped.Value;
        if (groups.Count == 0)
        {
            return new PostedCreditNotes([], [], []);
        }

        var billSources = await LoadOriginalsAsync(shipment, shop, groups, ct);
        if (billSources.IsError)
        {
            return billSources.Errors;
        }

        var (originals, supplier) = billSources.Value;

        var acceptedByLine = terms.Inputs.ToDictionary(line => line.ReturnLineId, line => line.AcceptedAmount);
        var context = new NoteContext(shipment, supplier, acceptedByLine, credit);
        var entries = new Dictionary<Guid, Guid>();
        var notes = new List<SupplierReturnCreditNoteDto>();
        var limits = new Dictionary<Guid, decimal>();
        var documents = originals.ToDictionary(original => original.Id);
        foreach (var input in inputs.OrderBy(input => input.OriginalBillId))
        {
            var original = documents[input.OriginalBillId];
            var lines = groups[input.OriginalBillId];
            var month = reporting.For(original.RecipientGstin);
            if (month.IsError)
            {
                return month.Errors;
            }

            var recorded = Record(context, original, lines, input, month.Value);
            if (recorded.IsError)
            {
                return recorded.Errors;
            }

            if (await locks.LockDocumentAndCheckExpenseAsync(recorded.Value, ct))
            {
                return Errors.SupplierBill.DuplicateDocument;
            }

            var staged = await poster.StageAsync(recorded.Value, [], ct);
            if (staged.IsError)
            {
                return staged.Errors;
            }

            if (staged.Value.LedgerEntryId is { } ledger)
            {
                var billed = SourceLimits(original);
                foreach (var line in lines)
                {
                    entries.Add(line.Id, ledger);
                    limits.Add(line.Id, billed[line.ReceiptValueId]);
                }
            }

            notes.Add(ToDto(recorded.Value));
        }

        return new PostedCreditNotes(entries, notes, limits);
    }

    private async Task<ErrorOr<(IReadOnlyList<SupplierBill> Originals, Supplier Supplier)>> LoadOriginalsAsync(
        SupplierReturn shipment,
        Shop shop,
        Dictionary<Guid, SupplierReturnLine[]> groups,
        CancellationToken ct)
    {
        var originals = await bills.GetDetailsAsync(shop.Id, groups.Keys, ct);
        if (originals.Count != groups.Count || originals.Any(bill => bill.Status != SupplierBillStatus.Recorded))
        {
            return BillErrors.OriginalBillInvalid;
        }

        var supplier = await suppliers.GetByIdAsync(shipment.SupplierId, ct);
        if (supplier is null || supplier.ShopId != shop.Id)
        {
            return Errors.Supplier.SupplierNotFound;
        }

        return (originals, supplier);
    }

    // Distribute a printed header round-off once, so repeated partial returns share the same cumulative line ceilings.
    private static Dictionary<Guid, decimal> SourceLimits(SupplierBill original)
    {
        var total = original.Lines.Sum(line => line.LineTotal);
        var result = new Dictionary<Guid, decimal>();
        var cumulative = 0m;
        var previousRoundOff = 0m;
        foreach (var line in original.Lines.OrderBy(line => line.LineNumber))
        {
            cumulative += line.LineTotal;
            var roundOff = total == 0m ? 0m : Round(original.RoundOff * cumulative / total);
            if (line.ReceiptValueId is { } lot)
            {
                result.Add(lot, line.LineTotal + roundOff - previousRoundOff);
            }

            previousRoundOff = roundOff;
        }

        return result;
    }

    private sealed record NoteContext(
        SupplierReturn Shipment,
        Supplier Supplier,
        Dictionary<Guid, decimal> Accepted,
        SupplierReturnCredit Credit);

    private static ErrorOr<SupplierBill> Record(
        NoteContext context,
        SupplierBill original,
        SupplierReturnLine[] returned,
        SupplierReturnCreditNoteInput request,
        GstReturnMonth returnMonth)
    {
        var (shipment, supplier, accepted, credit) = context;
        if (request.Lines is null || request.Lines.Count != returned.Length
            || !returned.Select(line => line.Id).ToHashSet().SetEquals(request.Lines.Select(line => line.ReturnLineId)))
        {
            return Errors.SupplierReturn.CreditNoteLinesInvalid;
        }

        var byId = request.Lines.ToDictionary(line => line.ReturnLineId);
        var total = returned.Sum(line => accepted[line.Id]);
        var input = new SupplierBillInput(
            SupplierBillDocumentType.CreditNote,
            SupplierBillSource.SupplierReturnCredit,
            request.SupplierDocumentNumber,
            request.SupplierDocumentDate,
            credit.BusinessDate,
            returnMonth,
            original.RecipientTaxRegime,
            original.RecipientGstin,
            original.RecipientStateCode,
            original.PlaceOfSupplyStateCode,
            original.ReverseCharge,
            request.RoundOff,
            total,
            null,
            original.PayableEffect == SupplierBillPayableEffect.Posted
                ? SupplierBillPayableEffect.Posted
                : SupplierBillPayableEffect.CarriedByReturnCredit,
            shipment.Id);
        var lines = new List<SupplierBillLineInput>(returned.Length);
        foreach (var line in returned)
        {
            var billed = original.Lines.SingleOrDefault(item => item.ReceiptValueId == line.ReceiptValueId);
            if (billed is null)
            {
                return BillErrors.OriginalBillInvalid;
            }

            var result = ProjectLine(line, original, billed, byId[line.Id]);
            if (result.IsError)
            {
                return result.Errors;
            }

            lines.Add(result.Value);
        }

        var note = SupplierBill.Record(supplier, input, lines, original, credit.CreatedBy, credit.AcceptedAt);
        if (note.IsError && note.FirstError == BillErrors.TotalMismatch)
        {
            return Errors.SupplierReturn.CreditNoteTotalMismatch;
        }

        return note;
    }

    private static ErrorOr<SupplierBillLineInput> ProjectLine(
        SupplierReturnLine line, SupplierBill original, SupplierBillLine billed, SupplierReturnCreditNoteLineInput entered)
    {
        if (entered.TaxableValue is < 0m or > SupplierBill.MaxAmount)
        {
            return BillErrors.LineInvalid;
        }

        var computedGst = Round(entered.TaxableValue * billed.RatePercent / 100m);
        var tax = entered.TaxOverride ?? computedGst;
        var cess = entered.Cess ?? Round(entered.TaxableValue * billed.CessRatePercent / 100m);
        if (tax is < 0m or > SupplierBill.MaxAmount || cess is < 0m or > SupplierBill.MaxAmount)
        {
            return BillErrors.TaxComponentsInvalid;
        }

        var split = GstComponentSplitter.SplitTax(entered.TaxableValue, billed.RatePercent, tax, original.IsInterstate, billed.IsUtgst);
        return new SupplierBillLineInput(
            line.ReceiptValueId,
            line.ItemId,
            null,
            billed.Description,
            billed.HsnSac,
            billed.Uqc,
            line.Quantity,
            billed.SupplyClass,
            entered.TaxableValue,
            billed.RatePercent,
            billed.CessRatePercent,
            new GstInwardTaxAmounts(
                original.IsInterstate ? split[0].Amount : 0m,
                original.IsInterstate ? 0m : split[0].Amount,
                original.IsInterstate ? 0m : split[1].Amount,
                cess),
            billed.ItcEligibility,
            billed.ItcNature);
    }

    internal static SupplierReturnCreditNoteDto ToDto(SupplierBill bill) =>
        new(bill.Id, bill.OriginalBillId, bill.SupplierDocumentNumber, bill.SupplierDocumentDate, bill.DocumentTotal);

    private static decimal Round(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);

    private static ErrorOr<Dictionary<Guid, SupplierReturnLine[]>> GroupByBill(
        SupplierReturn shipment,
        IReadOnlyList<PurchaseReceiptValue> receipts,
        IReadOnlyList<SupplierReturnCreditNoteInput> inputs)
    {
        if (receipts.Any(receipt => receipt.PayableBasis == SupplierPayableBasis.SupplierBills && receipt.SupplierBillId is null))
        {
            return Errors.SupplierReturn.ReturnRequiresBill;
        }

        var byReceipt = receipts.ToDictionary(receipt => receipt.Id);
        var groups = shipment.Lines.Where(line => byReceipt[line.ReceiptValueId].SupplierBillId.HasValue)
            .GroupBy(line => byReceipt[line.ReceiptValueId].SupplierBillId!.Value)
            .ToDictionary(group => group.Key, group => group.ToArray());
        if (!groups.Keys.ToHashSet().SetEquals(inputs.Select(input => input.OriginalBillId)))
        {
            return Errors.SupplierReturn.CreditNoteRequired;
        }

        return groups;
    }
}

internal sealed record PostedCreditNotes(
    Dictionary<Guid, Guid> LedgerByReturnLine,
    List<SupplierReturnCreditNoteDto> Notes,
    Dictionary<Guid, decimal> SourceLimits);

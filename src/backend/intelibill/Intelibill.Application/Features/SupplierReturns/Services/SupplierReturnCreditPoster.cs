using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Features.SupplierReturns.DTOs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using ReturnErrors = Intelibill.Domain.Common.Errors.SupplierReturn;

namespace Intelibill.Application.Features.SupplierReturns.Services;

/// <summary>Posts accepted commercial credit once inside the caller's operation transaction.</summary>
public sealed class SupplierReturnCreditPoster(
    ISupplierReturnRepository returns,
    ISupplierBillRepository bills,
    ISupplierLedgerEntryRepository ledger,
    SupplierReturnCreditNotes creditNotes)
{
    internal async Task<InwardPostingRequest> PrepareInwardPostingAsync(
        Guid shop, DateOnly date, IReadOnlyList<SupplierReturnCreditNoteInput> notes, CancellationToken ct)
    {
        var billIds = notes.Select(note => note.OriginalBillId).ToArray();
        var recipients = await bills.GetRecipientGstinsAsync(shop, billIds, ct);
        return new InwardPostingRequest(date, RecipientGstins: recipients);
    }

    internal async Task<ErrorOr<PostedCreditNotes>> PostAsync(
        SupplierReturn document,
        IReadOnlyList<SupplierReturnCreditLineInput> inputs,
        Guid actor,
        string reason,
        string? reference,
        Shop shop,
        IReadOnlyList<PurchaseReceiptValue> rows,
        IReadOnlyList<SupplierReturnCreditNoteInput> noteInputs,
        InwardGstReporting reporting,
        DateTimeOffset now,
        DateOnly date,
        CancellationToken ct)
    {
        if (inputs.Count != document.Lines.Count
            || inputs.Select(input => input.ReturnLineId).Distinct().Count() != inputs.Count
            || inputs.Any(input => !document.Lines.Any(line => line.Id == input.ReturnLineId)))
        {
            return Errors.SupplierReturn.CreditLinesInvalid;
        }

        if (document.Status == SupplierReturnStatus.CreditAccepted)
        {
            return ReturnErrors.CreditAlreadyAccepted;
        }

        var created = SupplierReturnCredit.Create(shop.Id, document.Id, actor, now, date, shop.BusinessTimeZoneId, reason, reference);
        if (created.IsError)
        {
            return created.Errors;
        }

        var credit = created.Value;
        var notes = await creditNotes.StageAsync(document, shop, rows, inputs, noteInputs, credit, reporting, ct);
        if (notes.IsError)
        {
            return notes.Errors;
        }

        var history = await returns.GetByReceiptsAsync(shop.Id, rows.Select(row => row.Id).ToArray(), ct);
        var byLot = history.Where(shipment => shipment.Credit is not null).SelectMany(shipment => shipment.Credit!.Lines)
            .GroupBy(line => line.ReceiptValueId)
            .ToDictionary(group => group.Key, group => group.Sum(line => line.AcceptedAmount));
        foreach (var input in inputs)
        {
            var line = document.Lines.Single(line => line.Id == input.ReturnLineId);
            var receipt = rows.Single(row => row.Id == line.ReceiptValueId);
            var sourceLimit = notes.Value.SourceLimits.GetValueOrDefault(line.Id, receipt.EffectiveTotalCost);
            var remaining = sourceLimit - byLot.GetValueOrDefault(receipt.Id);
            var posted = await StageLineAsync(document, credit, line, receipt, input.AcceptedAmount, remaining, notes.Value, ct);
            if (posted.IsError)
            {
                return posted.Errors;
            }
        }

        var accepted = document.AcceptCredit(credit);
        if (accepted.IsError)
        {
            return accepted.Errors;
        }

        await returns.AddCreditAsync(credit, ct);
        return notes.Value;
    }

    private async Task<ErrorOr<Success>> StageLineAsync(
        SupplierReturn document,
        SupplierReturnCredit credit,
        SupplierReturnLine line,
        PurchaseReceiptValue receipt,
        decimal amount,
        decimal remaining,
        PostedCreditNotes notes,
        CancellationToken ct)
    {
        if (amount < 0 || decimal.Round(amount, 2) != amount || amount > remaining)
        {
            return Errors.SupplierReturn.CreditLimitExceeded;
        }

        Guid? ledgerId = null;
        if (amount > 0m && notes.LedgerByReturnLine.TryGetValue(line.Id, out var sharedEntry))
        {
            ledgerId = sharedEntry;
        }
        else if (amount > 0m && receipt.PayableBasis == SupplierPayableBasis.ReceiptLots)
        {
            var result = SupplierLedgerEntry.Create(
                credit.ShopId,
                document.SupplierId,
                line.InventoryBatchId,
                SupplierLedgerEntryType.SupplierReturnCredit,
                -amount,
                credit.BusinessDate,
                document.ReturnNumber,
                credit.CreatedBy);
            if (result.IsError)
            {
                return result.Errors;
            }

            ledgerId = result.Value.Id;
            await ledger.AddAsync(result.Value, ct);
        }

        var fact = SupplierReturnCreditLine.Create(credit.ShopId, credit.Id, line.Id, receipt.Id, amount, ledgerId);
        if (fact.IsError)
        {
            return fact.Errors;
        }

        credit.AddLine(fact.Value);
        return Result.Success;
    }
}

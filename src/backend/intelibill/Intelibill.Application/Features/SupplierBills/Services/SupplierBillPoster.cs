using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.SupplierBills.Services;

public sealed class SupplierBillPoster(
    SupplierBillCostUpdater costUpdater,
    ISupplierBillRepository bills,
    IGstInwardLineRepository inward,
    ISupplierLedgerEntryRepository ledger)
{
    internal async Task<ErrorOr<SupplierBillPosting>> StageAsync(
        SupplierBill bill, IReadOnlyList<PurchaseReceiptValue> lots, CancellationToken ct)
    {
        if (await bills.ExistsDocumentAsync(
                bill.ShopId, bill.SupplierId, bill.FiscalYearStart, bill.DocumentType, bill.SupplierDocumentIdentity, ct))
        {
            return Errors.SupplierBill.DuplicateDocument;
        }

        foreach (var lot in lots)
        {
            var linked = lot.LinkBill(bill.Id);
            if (linked.IsError)
            {
                return linked.Errors;
            }
        }

        await costUpdater.ApplyAsync(bill, lots, bill.CreatedBy, bill.CreatedAt, ct);
        await bills.AddAsync(bill, ct);
        await inward.AddRangeAsync(GstInwardLineProjector.ForSupplierBill(bill), ct);
        return await StageLedgerAsync(bill, SupplierLedgerEntryType.BillRecorded, bill.PayableAmount, bill.BookingDate, bill.CreatedBy, ct);
    }

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    internal async Task<ErrorOr<Success>> StageReversalAsync(
        SupplierBill bill,
        IReadOnlyList<PurchaseReceiptValue> lots,
        DateOnly date,
        GstReturnMonth returnMonth,
        Guid actor,
        DateTimeOffset now,
        CancellationToken ct)
#pragma warning restore IB1004
    {
        foreach (var lot in lots)
        {
            lot.UnlinkBill();
        }

        await costUpdater.ApplyAsync(bill, lots, actor, now, ct);
        var originals = await inward.GetOriginalsAsync(bill.ShopId, bill.Id, ct);
        var reversal = GstInwardLineProjector.ForReversal(originals, date, returnMonth, actor, now);
        await inward.AddRangeAsync(reversal, ct);
        var entry = await StageLedgerAsync(bill, SupplierLedgerEntryType.BillVoided, -bill.PayableAmount, date, actor, ct);
        return entry.IsError ? entry.Errors : Result.Success;
    }

    private async Task<ErrorOr<SupplierBillPosting>> StageLedgerAsync(
        SupplierBill bill, SupplierLedgerEntryType type, decimal amount, DateOnly date, Guid actor, CancellationToken ct)
    {
        if (bill.PayableEffect != SupplierBillPayableEffect.Posted || amount == 0m)
        {
            return new SupplierBillPosting(null);
        }

        var entry = SupplierLedgerEntry.CreateForBill(bill.ShopId, bill.SupplierId, bill.Id, type, amount, date, actor);
        if (entry.IsError)
        {
            return entry.Errors;
        }

        await ledger.AddAsync(entry.Value, ct);
        return new SupplierBillPosting(entry.Value.Id);
    }
}

internal sealed record SupplierBillPosting(Guid? LedgerEntryId);

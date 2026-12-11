using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Sales;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.Exports.Tally;

namespace Intelibill.Infrastructure.Services.Exports;

internal static class TallySalesSource
{
#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    internal static async Task<ErrorOr<TallySupplementalResult>> ReadAsync(
        ExportReadSnapshot snapshot,
        Guid shopId,
        ExportWindow window,
        TallyLedgerResolver ledgers,
        IReadOnlyDictionary<Guid, string> banks,
        int remainingRows,
        CancellationToken ct)
#pragma warning restore IB1004
    {
        var counts = await snapshot.CountAsync(shopId, window, SalesExportLevel.LineItems, ExportReadSnapshot.TallyBudgetFormat, ct);
        if (counts.SourceRows > remainingRows)
        {
            return Errors.Export.ReadLimitExceeded(ExportReadLimits.SourceRows, counts.SourceRows, "tally", "xml");
        }

        if (counts.OutputRows > ExportReadLimits.FileRows)
        {
            return Errors.Export.RowLimitExceeded(ExportReadLimits.FileRows, counts.OutputRows, "tally", "xml");
        }

        ExportCursor? cursor = null;
        var vouchers = new List<AccountingVoucher>();
        var obsolete = new HashSet<string>(StringComparer.Ordinal);
        ExportPage page;
        do
        {
            page = await snapshot.ReadPageAsync(shopId, window, SalesExportLevel.LineItems, cursor, ExportReadLimits.PageSize, ct);
            var result = AddVouchers(page, snapshot, ledgers, banks, vouchers, obsolete);
            if (result.IsError)
            {
                return result.Errors;
            }
            cursor = page.NextCursor;
        }
        while (!page.IsComplete);

        return new TallySupplementalResult(vouchers, obsolete, (int)counts.SourceRows);
    }

    private static ErrorOr<Success> AddVouchers(
        ExportPage page,
        ExportReadSnapshot snapshot,
        TallyLedgerResolver ledgers,
        IReadOnlyDictionary<Guid, string> banks,
        List<AccountingVoucher> vouchers,
        HashSet<string> obsolete)
    {
        foreach (var summary in page.SummaryRows)
        {
            var sales = TallySalesVoucherBuilder.Sales(snapshot.LoadedSales[summary.SaleId], ledgers, banks);
            if (sales.IsError)
            {
                return sales.Errors;
            }

            vouchers.AddRange(sales.Value);
            var walkInReceipt = TallySalesVoucherBuilder.WalkInReceiptId(summary.SaleId);
            if (!sales.Value.Any(voucher => voucher.RemoteId == walkInReceipt))
            {
                obsolete.Add(walkInReceipt);
            }
        }

        foreach (var adjustment in page.ReturnAdjustments.Where(entry => entry.HasVoucher))
        {
            vouchers.Add(TallySalesVoucherBuilder.Return(
                adjustment,
                snapshot.LoadedSales[adjustment.SaleId],
                ledgers,
                (creditId, date) => TallySupplementalVouchers.StoreCreditReturnReversalLedger(
                    ledgers, creditId is { } id ? snapshot.LoadedTallyCreditNotes.GetValueOrDefault(id) : null, date)));
        }

        foreach (var cancellation in page.CancellationAdjustments)
        {
            if (!snapshot.LoadedSales.TryGetValue(cancellation.SaleId, out var original))
            {
                return Errors.Export.VoucherInvalid(cancellation.ReferenceNumber, "the original sale was not found");
            }
            var voucher = TallySalesVoucherBuilder.Cancellation(cancellation, original, ledgers);
            if (voucher.Lines.Count > 0)
            {
                vouchers.Add(voucher);
            }
        }

        return Result.Success;
    }
}

using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.Exports;

internal sealed partial class TallyInventoryExport(ApplicationDbContext db) : ITallyInventoryExport
{
#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public async Task<ErrorOr<TallyInventoryExportResult>> LoadAsync(
        Guid shopId,
        DateOnly from,
        DateOnly toInclusive,
        TimeZoneInfo shopTimeZone,
        IReadOnlyList<AccountingVoucher> vouchers,
        Func<decimal, string?, string> salesLedger,
        Func<decimal, string?, string> purchaseLedger,
        int remainingSourceRows,
        CancellationToken ct)
#pragma warning restore IB1004
    {
        var budget = new TallySourceBudget(remainingSourceRows);
        var period = new InventoryPeriod(
            shopId, from, toInclusive, TallyBusinessDates.StartUtc(from, shopTimeZone),
            TallyBusinessDates.EndUtc(toInclusive, shopTimeZone));
        var receiptCheck = await VerifyReceivedLotsAsync(period, budget, ct);
        if (receiptCheck.IsError)
        {
            return receiptCheck.Errors;
        }

        var offlineCheck = await VerifyOfflineStockAsync(period, budget, ct);
        if (offlineCheck.IsError)
        {
            return offlineCheck.Errors;
        }

        var sales = await ReadSalesAsync(shopId, VoucherIds(vouchers, "Sales"), budget, salesLedger, ct);
        if (sales.IsError)
        {
            return sales.Errors;
        }

        var purchases = await ReadPurchasesAsync(period, VoucherIds(vouchers, "Purchase"), budget, purchaseLedger, ct);
        if (purchases.IsError)
        {
            return purchases.Errors;
        }

        var adjustments = await ReadAdjustmentsAsync(period, budget, ct);
        if (adjustments.IsError)
        {
            return adjustments.Errors;
        }

        var physicalReturns = await ReadReturnsAsync(period, budget, ct);
        if (physicalReturns.IsError)
        {
            return physicalReturns.Errors;
        }

        var freeSales = await ReadFreeSalesAsync(period, budget, ct);
        if (freeSales.IsError)
        {
            return freeSales.Errors;
        }

        var freePurchases = await ReadFreePurchasesAsync(period, budget, ct);
        if (freePurchases.IsError)
        {
            return freePurchases.Errors;
        }

        var allocations = sales.Value.Concat(purchases.Value).ToLookup(row => row.VoucherId.ToString("D"), row => row.Line);
        var allVouchers = vouchers.Select(voucher => allocations.Contains(voucher.RemoteId)
            ? voucher with { Inventory = allocations[voucher.RemoteId].ToArray() }
            : voucher).ToList();
        allVouchers.AddRange(adjustments.Value.Where(row => !row.Adjustment.IsVoided).Select(row => ToJournal(row, shopTimeZone)));
        allVouchers.AddRange(physicalReturns.Value);
        allVouchers.AddRange(freeSales.Value);
        allVouchers.AddRange(freePurchases.Value);
        var voided = adjustments.Value.Where(row => row.Adjustment.IsVoided)
            .Select(row => row.Adjustment.Id.ToString("D")).ToArray();
        return new TallyInventoryExportResult(allVouchers, voided, budget.Used);
    }

    private async Task<ErrorOr<List<StockAdjustment>>> ReadAdjustmentsAsync(
        InventoryPeriod period, TallySourceBudget budget, CancellationToken ct) =>
        await budget.ReadAsync(
            db.InventoryAdjustments.AsNoTracking()
                .Where(row => row.ShopId == period.ShopId
                    && ((row.PerformedAt >= period.Start && row.PerformedAt < period.End)
                        || (row.IsVoided && row.VoidedAt >= period.Start && row.VoidedAt < period.End)))
                .OrderBy(row => row.Id)
                .Select(row => new StockAdjustment(row, row.Item.UnitCode, row.Item.QuantityScale)), ct);

    private async Task<ErrorOr<Success>> VerifyReceivedLotsAsync(InventoryPeriod period, TallySourceBudget budget, CancellationToken ct)
    {
        var receipts = await budget.ReadAsync(
            db.PurchaseReceiptValues.AsNoTracking().Where(row =>
                    row.ShopId == period.ShopId && row.ReceivedAt >= period.Start && row.ReceivedAt < period.End)
                .OrderBy(row => row.Id)
                .Select(row => db.SupplierBills.Any(bill => bill.ShopId == period.ShopId && bill.Id == row.SupplierBillId
                    && bill.Status == SupplierBillStatus.Recorded && bill.DocumentType == SupplierBillDocumentType.Invoice
                    && bill.BookingDate >= period.From && bill.BookingDate <= period.To
                    && db.SupplierBillLines.Any(line => line.ShopId == period.ShopId && line.SupplierBillId == bill.Id
                        && line.ReceiptValueId == row.Id))), ct);
        if (receipts.IsError)
        {
            return receipts.Errors;
        }

        var missing = receipts.Value.Count(billed => !billed);
        return missing == 0 ? Result.Success : Errors.TallyExport.ItemModeUnbilledStock(missing);
    }

    private static Guid[] VoucherIds(IReadOnlyList<AccountingVoucher> vouchers, string type) =>
        vouchers.Where(voucher => voucher.Type == type)
            .Select(voucher => Guid.TryParse(voucher.RemoteId, out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty)
            .Distinct().ToArray();

    private async Task<ErrorOr<Success>> VerifyOfflineStockAsync(
        InventoryPeriod period, TallySourceBudget budget, CancellationToken ct)
    {
        var issues = await budget.ReadAsync(
            db.ReconciliationIssues.AsNoTracking().Where(issue =>
                    issue.ShopId == period.ShopId && issue.IssueType == ReconciliationIssueType.StockVariance
                    && issue.PrintedQuantity > issue.ConsumedQuantity
                    && (db.Sales.Any(sale => sale.Id == issue.SaleId && sale.ShopId == period.ShopId
                            && sale.BusinessDate >= period.From && sale.BusinessDate <= period.To)
                        || (issue.ResolutionStockTransactionId.HasValue
                            && issue.ResolvedAt >= period.Start && issue.ResolvedAt < period.End)))
                .OrderBy(issue => issue.Id)
                .Select(issue => issue.Id), ct);
        if (issues.IsError)
        {
            return issues.Errors;
        }

        return issues.Value.Count == 0
            ? Result.Success
            : Errors.Export.VoucherInvalid("Item invoice", "an offline sale's printed quantity differs from its recorded stock movement");
    }

    private async Task<ErrorOr<List<InventoryAllocation>>> ReadSalesAsync(
        Guid shopId, Guid[] voucherIds, TallySourceBudget budget, Func<decimal, string?, string> resolve, CancellationToken ct)
    {
        var sales = await budget.ReadAsync(
            db.Sales.AsNoTracking().Where(sale => sale.ShopId == shopId && voucherIds.Contains(sale.Id))
                .OrderBy(sale => sale.Id)
                .Select(sale => new { sale.Id, sale.InvoiceDocument }), ct);
        if (sales.IsError)
        {
            return sales.Errors;
        }

        var goods = await budget.ReadAsync(
            from line in db.SaleItems.AsNoTracking()
            join item in db.Items.AsNoTracking() on line.ItemId equals (Guid?)item.Id
            where line.ShopId == shopId && item.ShopId == shopId && voucherIds.Contains(line.SaleId)
                && line.LineType == SaleLineType.Goods && line.InventoryBatchId.HasValue
            orderby line.Id
            select new SaleStockLine(line.SaleId, line.Id, item.Id, line.InventoryBatchId!.Value,
                item.UnitCode, item.QuantityScale, line.Quantity, line.TaxableAmount, line.TaxRatePercent), ct);
        if (goods.IsError)
        {
            return goods.Errors;
        }

        var frozen = sales.Value.ToDictionary(sale => sale.Id, sale => (sale.InvoiceDocument?.Lines ?? [])
            .Where(line => line.SaleItemId.HasValue).ToDictionary(line => line.SaleItemId!.Value));
        return goods.Value.Select(line =>
        {
            var snapshot = frozen[line.SaleId].GetValueOrDefault(line.SaleLineId);
            var amount = snapshot?.TaxableValue ?? line.Amount;
            var ledger = resolve(snapshot?.TaxRatePercent ?? line.TaxRate, snapshot?.SupplyClass?.ToString());
            return new InventoryAllocation(line.SaleId, Allocation(
                (line.ItemId, line.BatchId), (line.UnitCode, line.QuantityScale), line.Quantity, amount, false, ledger));
        }).ToList();
    }

    private async Task<ErrorOr<List<InventoryAllocation>>> ReadPurchasesAsync(
        InventoryPeriod period, Guid[] voucherIds, TallySourceBudget budget, Func<decimal, string?, string> resolve, CancellationToken ct)
    {
        var stock = await ReadPurchaseStockAsync(period,
            db.SupplierBills.AsNoTracking().Where(bill => voucherIds.Contains(bill.Id)), budget, ct);
        if (stock.IsError)
        {
            return stock.Errors;
        }

        var allocations = new List<InventoryAllocation>();
        foreach (var row in stock.Value)
        {
            var amount = TallySupplementalVouchers.PurchaseBaseAmount(row.Bill, row.Line);
            var ledger = resolve(row.Line.RatePercent, row.Line.SupplyClass.ToString());
            allocations.Add(new InventoryAllocation(row.Bill.Id, Allocation(
                (row.Lot.ItemId, row.Lot.InventoryBatchId), (row.Unit, row.Scale), row.Lot.ReceivedQuantity, amount, true, ledger)));
        }

        return allocations;
    }

    private async Task<ErrorOr<List<PurchaseStockLine>>> ReadPurchaseStockAsync(
        InventoryPeriod period, IQueryable<SupplierBill> bills, TallySourceBudget budget, CancellationToken ct)
    {
        var stock = await budget.ReadAsync(
            from line in db.SupplierBillLines.AsNoTracking()
            join bill in bills on line.SupplierBillId equals bill.Id
            join lot in db.PurchaseReceiptValues.AsNoTracking() on line.ReceiptValueId equals (Guid?)lot.Id
            join item in db.Items.AsNoTracking() on lot.ItemId equals item.Id
            where line.ShopId == period.ShopId && bill.ShopId == period.ShopId && lot.ShopId == period.ShopId
                && item.ShopId == period.ShopId && bill.DocumentType == SupplierBillDocumentType.Invoice
            orderby line.SupplierBillId, line.LineNumber
            select new PurchaseStockLine(bill, line, lot, item.UnitCode, item.QuantityScale), ct);
        if (stock.IsError)
        {
            return stock.Errors;
        }

        foreach (var row in stock.Value)
        {
            if (row.Lot.ReceivedAt < period.Start || row.Lot.ReceivedAt >= period.End)
            {
                return Errors.Export.VoucherInvalid(
                    row.Bill.SupplierDocumentNumber, "the linked receipt is outside the selected item-invoice export window");
            }

            if ((row.Line.ItemId.HasValue && row.Line.ItemId != row.Lot.ItemId)
                || row.Line.Quantity != row.Lot.ReceivedQuantity)
            {
                return Errors.Export.VoucherInvalid(row.Bill.SupplierDocumentNumber, "stock quantities do not match the linked receipt");
            }
        }

        return stock.Value;
    }

    private static AccountingVoucher ToJournal(StockAdjustment row, TimeZoneInfo zone)
    {
        var adjustment = row.Adjustment;
        var id = adjustment.Id.ToString("D");
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(adjustment.PerformedAt, zone).DateTime);
        var line = new AccountingInventoryLine(
            TallyStockNames.Item(adjustment.ItemId), TallyStockNames.Batch(adjustment.InventoryBatchId),
            TallyStockNames.Unit(row.Unit, row.Scale), row.Scale, adjustment.Quantity, adjustment.UnitCost,
            adjustment.CostImpact, adjustment.Direction == InventoryAdjustmentDirection.Increase, null, false);
        return StockJournal(id, adjustment.AdjustmentNumber, date, adjustment.Reason.ToString(), [line]);
    }

    private static AccountingVoucher StockJournal(
        string id, string number, DateOnly date, string narration, IReadOnlyList<AccountingInventoryLine> lines) =>
        new(id, number, "Stock Journal", date, number, date, narration, []) { Inventory = lines };

    private static AccountingInventoryLine Allocation(
        (Guid ItemId, Guid BatchId) stock,
        (string? Unit, int Scale) measurement,
        decimal quantity,
        decimal amount,
        bool stockIn,
        string ledger) =>
        new(
            TallyStockNames.Item(stock.ItemId),
            TallyStockNames.Batch(stock.BatchId),
            TallyStockNames.Unit(measurement.Unit, measurement.Scale),
            measurement.Scale, quantity, quantity > 0m ? amount / quantity : 0m, amount, stockIn, ledger, stockIn);

    private sealed record InventoryPeriod(Guid ShopId, DateOnly From, DateOnly To, DateTimeOffset Start, DateTimeOffset End);
    private sealed record InventoryAllocation(Guid VoucherId, AccountingInventoryLine Line);
    private sealed record StockAdjustment(InventoryAdjustment Adjustment, string? Unit, int Scale);
    private sealed record SaleStockLine(
        Guid SaleId, Guid SaleLineId, Guid ItemId, Guid BatchId, string? UnitCode, int QuantityScale,
        decimal Quantity, decimal Amount, decimal TaxRate);
    private sealed record PurchaseStockLine(
        SupplierBill Bill, SupplierBillLine Line, PurchaseReceiptValue Lot, string? Unit, int Scale);
}

using ErrorOr;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.Exports;

internal sealed partial class TallyInventoryExport
{
    private async Task<ErrorOr<List<AccountingVoucher>>> ReadFreeSalesAsync(
        InventoryPeriod period, TallySourceBudget budget, CancellationToken ct)
    {
        var rows = await budget.ReadAsync(
            from line in db.SaleItems.AsNoTracking()
            join sale in db.Sales.AsNoTracking() on line.SaleId equals sale.Id
            join item in db.Items.AsNoTracking() on line.ItemId equals (Guid?)item.Id
            where line.ShopId == period.ShopId && sale.ShopId == period.ShopId && item.ShopId == period.ShopId
                && sale.BusinessDate >= period.From && sale.BusinessDate <= period.To && sale.TotalAmount == 0m
                && line.LineType == SaleLineType.Goods && line.InventoryBatchId.HasValue
            orderby line.Id
            select new FreeSaleStock(sale.Id, sale.InvoiceNumber, sale.BusinessDate, item.Id, line.InventoryBatchId!.Value,
                item.UnitCode, item.QuantityScale, line.Quantity, line.CostPrice), ct);
        if (rows.IsError)
        {
            return rows.Errors;
        }

        return rows.Value.GroupBy(row => new { row.Id, row.Number, row.Date })
            .Select(group => StockJournal(
                $"{group.Key.Id:D}-stock", group.Key.Number, group.Key.Date, "Goods issued on zero-value sale",
                group.Select(row => Movement(
                    (row.ItemId, row.BatchId), (row.Unit, row.Scale), row.Quantity, row.Cost, Round(row.Cost * row.Quantity), false))
                    .ToArray()))
            .ToList();
    }

    private async Task<ErrorOr<List<AccountingVoucher>>> ReadFreePurchasesAsync(
        InventoryPeriod period, TallySourceBudget budget, CancellationToken ct)
    {
        var bills = db.SupplierBills.AsNoTracking().Where(bill => bill.Status == SupplierBillStatus.Recorded
            && bill.BookingDate >= period.From && bill.BookingDate <= period.To && bill.DocumentTotal == 0m);
        var stock = await ReadPurchaseStockAsync(period, bills, budget, ct);
        if (stock.IsError)
        {
            return stock.Errors;
        }

        return stock.Value.GroupBy(row => new { row.Bill.Id, row.Bill.SupplierDocumentNumber, row.Bill.BookingDate })
            .Select(group => StockJournal(
                $"{group.Key.Id:D}-stock", group.Key.SupplierDocumentNumber, group.Key.BookingDate,
                "Goods received on zero-value purchase", group.Select(FreePurchaseMovement).ToArray()))
            .ToList();
    }

    private static AccountingInventoryLine FreePurchaseMovement(PurchaseStockLine row)
    {
        var amount = TallySupplementalVouchers.PurchaseBaseAmount(row.Bill, row.Line);
        return Movement((row.Lot.ItemId, row.Lot.InventoryBatchId), (row.Unit, row.Scale), row.Lot.ReceivedQuantity,
            amount / row.Lot.ReceivedQuantity, amount, true);
    }

    private sealed record FreeSaleStock(
        Guid Id, string Number, DateOnly Date, Guid ItemId, Guid BatchId, string? Unit, int Scale, decimal Quantity, decimal Cost);
}

using ErrorOr;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.Exports;

internal sealed partial class TallyInventoryExport
{
    private async Task<ErrorOr<List<AccountingVoucher>>> ReadReturnsAsync(
        InventoryPeriod period, TallySourceBudget budget, CancellationToken ct)
    {
        var customerReturns = await ReadCustomerReturnsAsync(period, budget, ct);
        if (customerReturns.IsError)
        {
            return customerReturns.Errors;
        }

        var cancellations = await ReadCancellationsAsync(period, budget, ct);
        if (cancellations.IsError)
        {
            return cancellations.Errors;
        }

        var shipments = await ReadSupplierShipmentsAsync(period, budget, ct);
        if (shipments.IsError)
        {
            return shipments.Errors;
        }

        return customerReturns.Value.Concat(cancellations.Value).Concat(shipments.Value).ToList();
    }

    private async Task<ErrorOr<List<AccountingVoucher>>> ReadCustomerReturnsAsync(
        InventoryPeriod period, TallySourceBudget budget, CancellationToken ct)
    {
        var rows = await budget.ReadAsync(
            from line in db.SaleReturnItems.AsNoTracking()
            join saleReturn in db.SaleReturns.AsNoTracking() on line.SaleReturnId equals saleReturn.Id
            join sold in db.SaleItems.AsNoTracking() on line.SaleItemId equals sold.Id
            join item in db.Items.AsNoTracking() on sold.ItemId equals (Guid?)item.Id
            where line.ShopId == period.ShopId && saleReturn.ShopId == period.ShopId
                && sold.ShopId == period.ShopId && item.ShopId == period.ShopId && sold.InventoryBatchId.HasValue
                && line.Condition == SaleReturnCondition.Restockable
                && (saleReturn.BusinessDate >= period.From && saleReturn.BusinessDate <= period.To
                    || saleReturn.VoidedBusinessDate >= period.From && saleReturn.VoidedBusinessDate <= period.To)
            orderby line.Id
            select new PhysicalReturn(saleReturn.Id, saleReturn.ReturnNumber, saleReturn.BusinessDate, saleReturn.VoidedBusinessDate,
                item.Id, sold.InventoryBatchId!.Value, item.UnitCode, item.QuantityScale, line.Quantity, line.OriginalCostPrice), ct);
        if (rows.IsError)
        {
            return rows.Errors;
        }

        return rows.Value.GroupBy(row => (row.Id, row.Number, row.Date, row.VoidDate))
            .SelectMany(group => CustomerReturnJournals(group.Key, group, period)).ToList();
    }

    private static IEnumerable<AccountingVoucher> CustomerReturnJournals(
        (Guid Id, string Number, DateOnly Date, DateOnly? VoidDate) original,
        IEnumerable<PhysicalReturn> lines,
        InventoryPeriod period)
    {
        var journalLines = lines.Select(row => Movement(
            (row.ItemId, row.BatchId), (row.Unit, row.Scale), row.Quantity, row.Cost, Round(row.Cost * row.Quantity), true)).ToArray();
        if (original.Date >= period.From && original.Date <= period.To)
        {
            yield return StockJournal(
                $"{original.Id:D}-stock", original.Number, original.Date, "Goods received on customer return", journalLines);
        }

        if (original.VoidDate is { } date && date >= period.From && date <= period.To)
        {
            yield return StockJournal(
                $"{original.Id:D}-void-stock", $"{original.Number}-void", date, "Stock reversal on customer return void",
                journalLines.Select(line => line with { IsStockIn = false }).ToArray());
        }
    }

    private async Task<ErrorOr<List<AccountingVoucher>>> ReadCancellationsAsync(
        InventoryPeriod period, TallySourceBudget budget, CancellationToken ct)
    {
        var rows = await budget.ReadAsync(
            from line in db.SaleCancellationLines.AsNoTracking()
            join sale in db.SaleCancellations.AsNoTracking() on line.SaleCancellationId equals sale.Id
            join item in db.Items.AsNoTracking() on line.ItemId equals item.Id
            where line.ShopId == period.ShopId && sale.ShopId == period.ShopId && item.ShopId == period.ShopId
                && sale.BusinessDate >= period.From && sale.BusinessDate <= period.To
            orderby line.Id
            select new CancellationStock(sale.Id, sale.ReferenceNumber, sale.BusinessDate, item.Id,
                line.InventoryBatchId, item.UnitCode, item.QuantityScale, line.Quantity, line.OriginalCostPrice,
                line.RecordedCostAmount), ct);
        if (rows.IsError)
        {
            return rows.Errors;
        }

        return rows.Value.GroupBy(row => new { row.Id, row.Number, row.Date })
            .Select(group => StockJournal(
                $"{group.Key.Id:D}-stock", group.Key.Number, group.Key.Date, "Goods restored on sale cancellation",
                group.Select(row => Movement((row.ItemId, row.BatchId), (row.Unit, row.Scale), row.Quantity, row.Cost, row.Amount, true))
                    .ToArray())).ToList();
    }

    private async Task<ErrorOr<List<AccountingVoucher>>> ReadSupplierShipmentsAsync(
        InventoryPeriod period, TallySourceBudget budget, CancellationToken ct)
    {
        var affectedReceipts =
            from line in db.SupplierReturnLines.AsNoTracking()
            join shipment in db.SupplierReturns.AsNoTracking() on line.SupplierReturnId equals shipment.Id
            where line.ShopId == period.ShopId && shipment.ShopId == period.ShopId
                && shipment.BusinessDate >= period.From && shipment.BusinessDate <= period.To
            select line.ReceiptValueId;
        var rows = await budget.ReadAsync(
            from line in db.SupplierReturnLines.AsNoTracking()
            join shipment in db.SupplierReturns.AsNoTracking() on line.SupplierReturnId equals shipment.Id
            join item in db.Items.AsNoTracking() on line.ItemId equals item.Id
            where line.ShopId == period.ShopId && shipment.ShopId == period.ShopId && item.ShopId == period.ShopId
                && shipment.BusinessDate <= period.To && affectedReceipts.Contains(line.ReceiptValueId)
            orderby shipment.ShippedAt, line.Id
            select new SupplierShipmentStock(shipment.Id, shipment.ReturnNumber, shipment.BusinessDate, line.ReceiptValueId,
                item.Id, line.InventoryBatchId, item.UnitCode, item.QuantityScale, line.Quantity,
                line.ReceivedQuantity, line.EffectiveTotalCost), ct);
        if (rows.IsError)
        {
            return rows.Errors;
        }

        return ApplyShipmentCosts(rows.Value, period.From).GroupBy(row => new { row.Id, row.Number, row.Date })
            .Select(group => StockJournal(
                $"{group.Key.Id:D}-stock", group.Key.Number, group.Key.Date, "Goods shipped on supplier return",
                group.Select(row => Movement((row.ItemId, row.BatchId), (row.Unit, row.Scale), row.Quantity, row.Cost, row.Amount, false))
                    .ToArray())).ToList();
    }

    private static IEnumerable<CancellationStock> ApplyShipmentCosts(IEnumerable<SupplierShipmentStock> rows, DateOnly start)
    {
        // Allocate rounding differences to the shipment that crosses a paise boundary, even across export windows.
        var cumulative = new Dictionary<Guid, decimal>();
        foreach (var row in rows)
        {
            var previous = cumulative.GetValueOrDefault(row.ReceiptId);
            var total = previous + row.TotalCost * row.Quantity / row.ReceivedQuantity;
            cumulative[row.ReceiptId] = total;
            if (row.Date >= start)
            {
                yield return new CancellationStock(
                    row.Id, row.Number, row.Date, row.ItemId, row.BatchId, row.Unit, row.Scale, row.Quantity,
                    row.TotalCost / row.ReceivedQuantity, Round(total) - Round(previous));
            }
        }
    }

    private static decimal Round(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    private static AccountingInventoryLine Movement(
        (Guid ItemId, Guid BatchId) stock,
        (string? Unit, int Scale) measurement,
        decimal quantity,
        decimal cost,
        decimal amount,
        bool stockIn) =>
        new(
            TallyStockNames.Item(stock.ItemId),
            TallyStockNames.Batch(stock.BatchId),
            TallyStockNames.Unit(measurement.Unit, measurement.Scale),
            measurement.Scale, quantity, cost, amount, stockIn, null, false);

    private sealed record PhysicalReturn(Guid Id, string Number, DateOnly Date, DateOnly? VoidDate,
        Guid ItemId, Guid BatchId, string? Unit, int Scale, decimal Quantity, decimal Cost);
    private sealed record CancellationStock(Guid Id, string Number, DateOnly Date, Guid ItemId, Guid BatchId,
        string? Unit, int Scale, decimal Quantity, decimal Cost, decimal Amount);
    private sealed record SupplierShipmentStock(
        Guid Id, string Number, DateOnly Date, Guid ReceiptId, Guid ItemId, Guid BatchId, string? Unit, int Scale,
        decimal Quantity, decimal ReceivedQuantity, decimal TotalCost);
}

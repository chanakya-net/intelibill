using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.Exports;

internal static class TallyOpeningStock
{
    internal static async Task<ErrorOr<List<TallyOpeningStockBatch>>> ReadAsync(
        ApplicationDbContext db, Guid shopId, DateTimeOffset cutoff, TallySourceBudget budget, CancellationToken ct)
    {
        var batches = await budget.ReadAsync(
            db.InventoryBatches.AsNoTracking()
                .Where(batch => batch.ShopId == shopId && batch.CreatedAt < cutoff)
                .OrderBy(batch => batch.Id)
                .Select(batch => new OpeningBatch(
                    batch.Id, batch.Quantity, batch.CostPrice, batch.RecoverableTaxPerUnit, new TallyStockMaster(
                        batch.ItemId, batch.Item.Name, batch.Item.UnitCode, batch.Item.QuantityScale,
                        batch.Item.HsnCode, batch.Item.DefaultTaxRatePercent, batch.Item.SupplyClass))), ct);
        if (batches.IsError)
        {
            return batches.Errors;
        }

        var transactions = await budget.ReadAsync(
            from movement in db.StockTransactions.AsNoTracking()
            join batch in db.InventoryBatches.AsNoTracking() on movement.InventoryBatchId equals batch.Id
            where movement.ShopId == shopId && batch.ShopId == shopId && batch.CreatedAt < cutoff
            orderby movement.Id
            select new { movement.InventoryBatchId, movement.Quantity, movement.PerformedAt }, ct);
        if (transactions.IsError)
        {
            return transactions.Errors;
        }

        var revisions = await budget.ReadAsync(
            db.BatchPriceRevisions.AsNoTracking().Where(row =>
                    row.ShopId == shopId && row.PerformedAt >= cutoff && row.PreviousRecoverableTaxPerUnit.HasValue
                    && db.InventoryBatches.Any(batch => batch.ShopId == shopId && batch.Id == row.InventoryBatchId
                        && batch.CreatedAt < cutoff))
                .OrderBy(row => row.PerformedAt).ThenBy(row => row.Id)
                .Select(row => new { row.InventoryBatchId, row.PreviousRecoverableTaxPerUnit }), ct);
        if (revisions.IsError)
        {
            return revisions.Errors;
        }

        var quantities = transactions.Value.ToLookup(row => row.InventoryBatchId);
        var tax = revisions.Value.ToLookup(row => row.InventoryBatchId);
        var result = new List<TallyOpeningStockBatch>();
        foreach (var batch in batches.Value.OrderBy(batch => batch.Id))
        {
            var movements = quantities[batch.Id];
            var quantity = movements.Where(row => row.PerformedAt < cutoff).Sum(row => row.Quantity);
            if (quantity < 0m || decimal.Round(quantity, batch.Item.QuantityScale) != quantity
                || movements.Sum(row => row.Quantity) != batch.CurrentQuantity)
            {
                return Errors.Export.VoucherInvalid("Opening stock", "recorded movements do not reconcile to the stock batch");
            }

            if (quantity == 0m)
            {
                continue;
            }

            var recoverableTax = tax[batch.Id].FirstOrDefault()?.PreviousRecoverableTaxPerUnit ?? batch.CurrentRecoverableTax;
            result.Add(new TallyOpeningStockBatch(
                batch.Item, batch.Id, quantity, Math.Max(0m, batch.Cost - recoverableTax), Value(quantity, batch.Cost, recoverableTax)));
        }

        return result;
    }

    internal static decimal Value(decimal quantity, decimal recordedCost, decimal recoverableTax) =>
        decimal.Round(quantity * Math.Max(0m, recordedCost - recoverableTax), 2, MidpointRounding.AwayFromZero);

    private sealed record OpeningBatch(
        Guid Id, decimal CurrentQuantity, decimal Cost, decimal CurrentRecoverableTax, TallyStockMaster Item);
}

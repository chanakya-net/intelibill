using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.SupplierBills.Services;

public sealed class SupplierBillCostUpdater(
    IInventoryBatchRepository batches,
    IBatchPriceRevisionRepository revisions,
    IShopRepository shops,
    ISupplierReturnRepository returns)
{
    internal async Task ApplyAsync(
        SupplierBill bill, IReadOnlyList<PurchaseReceiptValue> lots, Guid actor, DateTimeOffset at, CancellationToken ct)
    {
        if (lots.Count == 0 || bill.DocumentType != SupplierBillDocumentType.Invoice)
        {
            return;
        }

        if (bill.Status == SupplierBillStatus.Recorded)
        {
            var shop = await shops.GetByIdAsync(bill.ShopId, ct);
            if (shop?.InventoryCostBasisSince is not { } effective || effective > bill.BookingDate || shop.TaxRegime != TaxRegime.Regular)
            {
                return;
            }
        }

        var ids = lots.Select(l => l.InventoryBatchId).ToArray();
        var affected = await batches.GetForCostUpdateAsync(bill.ShopId, ids, ct);
        var byId = affected.ToDictionary(b => b.Id);
        var linked = bill.Lines.Where(l => l.ReceiptValueId.HasValue).GroupBy(l => l.ReceiptValueId!.Value).ToArray();
        var credits = linked.ToDictionary(g => g.Key, g => g.Sum(l => l.ItcIgst + l.ItcCgst + l.ItcSgstUtgst + l.ItcCess));
        var billed = linked.ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
        var units = bill.Status == SupplierBillStatus.Voided
            ? lots.ToDictionary(l => l.Id, l => l.ReceivedQuantity)
            : await UnitsSharingTheCreditAsync(bill.ShopId, lots, billed, ct);
        foreach (var lot in lots)
        {
            var batch = byId[lot.InventoryBatchId];
            var credit = bill.Status == SupplierBillStatus.Voided ? 0m : credits.GetValueOrDefault(lot.Id);
            var unit = decimal.Round(credit / units[lot.Id], 4, MidpointRounding.AwayFromZero);
            if (!batch.PurchaseTaxIncluded || unit == batch.RecoverableTaxPerUnit)
            {
                continue;
            }

            var previous = batch.RecoverableTaxPerUnit;
            batch.SetRecoverableTaxPerUnit(unit, actor);
            await revisions.AddAsync(BatchPriceRevision.FromBillCostUpdate(batch, bill.Id, previous, actor, at), ct);
        }
    }

    // The credit is spread over the units the lot keeps. An invoice for the whole receipt spreads it over every
    // received unit, as goods shipped back are reversed by the supplier's credit note. A shorter invoice covers only
    // what the shop kept, so its credit is spread over the received units less those already shipped back.
    private async Task<Dictionary<Guid, decimal>> UnitsSharingTheCreditAsync(
        Guid shopId, IReadOnlyList<PurchaseReceiptValue> lots, Dictionary<Guid, decimal> billed, CancellationToken ct)
    {
        var shortBilled = lots.Where(l => l.HasSupplierReturns && billed.GetValueOrDefault(l.Id) < l.ReceivedQuantity)
            .Select(l => l.Id)
            .ToArray();
        var shippedBack = shortBilled.Length == 0
            ? new Dictionary<Guid, decimal>()
            : await returns.GetShippedQuantitiesAsync(shopId, shortBilled, ct);
        return lots.ToDictionary(
            l => l.Id,
            l => Math.Max(billed.GetValueOrDefault(l.Id), l.ReceivedQuantity - shippedBack.GetValueOrDefault(l.Id)));
    }
}

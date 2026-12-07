using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.SupplierBills.Services;

public sealed class SupplierBillCostUpdater(
    IInventoryBatchRepository batches,
    IBatchPriceRevisionRepository revisions,
    IShopRepository shops)
{
    internal async Task ApplyAsync(
        SupplierBill bill, IReadOnlyList<PurchaseReceiptValue> lots, Guid actor, DateTimeOffset at, CancellationToken ct)
    {
        if (lots.Count == 0 || bill.DocumentType != SupplierBillDocumentType.Invoice)
            return;

        if (bill.Status == SupplierBillStatus.Recorded)
        {
            var shop = await shops.GetByIdAsync(bill.ShopId, ct);
            if (shop?.InventoryCostBasisSince is not { } effective || effective > bill.BookingDate || shop.TaxRegime != TaxRegime.Regular)
                return;
        }

        var ids = lots.Select(l => l.InventoryBatchId).ToArray();
        var affected = await batches.GetForCostUpdateAsync(bill.ShopId, ids, ct);
        var byId = affected.ToDictionary(b => b.Id);
        var credits = bill.Lines.Where(l => l.ReceiptValueId.HasValue)
            .GroupBy(l => l.ReceiptValueId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.ItcIgst + l.ItcCgst + l.ItcSgstUtgst + l.ItcCess));
        foreach (var lot in lots)
        {
            var batch = byId[lot.InventoryBatchId];
            var credit = bill.Status == SupplierBillStatus.Voided ? 0m : credits.GetValueOrDefault(lot.Id);
            var unit = decimal.Round(credit / lot.ReceivedQuantity, 4, MidpointRounding.AwayFromZero);
            if (!batch.PurchaseTaxIncluded || unit == batch.RecoverableTaxPerUnit)
                continue;

            var previous = batch.RecoverableTaxPerUnit;
            batch.SetRecoverableTaxPerUnit(unit, actor);
            await revisions.AddAsync(BatchPriceRevision.FromBillCostUpdate(batch, bill.Id, previous, actor, at), ct);
        }
    }
}

using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using BillErrors = Intelibill.Domain.Common.Errors.SupplierBill;

namespace Intelibill.Application.Features.SupplierBills.Services;

public sealed class SupplierBillDraftLoader(
    ISupplierRepository suppliers,
    ISupplierBillRepository bills,
    IItemRepository items,
    IServiceRepository services,
    ISupplierReturnRepository returns)
{
    internal static Guid[] ReceiptIds(SupplierBillRequest request) =>
        request.Lines.Select(line => line.ReceiptValueId).OfType<Guid>().Distinct().ToArray();

    internal async Task<ErrorOr<SupplierBillBooking>> LoadAsync(
        Shop shop, SupplierBillRequest request, DateOnly bookingDate, CancellationToken ct)
    {
        var supplier = await suppliers.GetByIdAsync(request.SupplierId, ct);
        if (supplier is null || supplier.ShopId != shop.Id)
        {
            return Errors.Supplier.SupplierNotFound;
        }

        var original = request.OriginalBillId is { } id ? await bills.GetDetailAsync(shop.Id, id, ct) : null;
        if (request.OriginalBillId.HasValue && original is null)
        {
            return BillErrors.OriginalBillInvalid;
        }

        var ids = ReceiptIds(request);
        if (ids.Length != request.Lines.Count(line => line.ReceiptValueId.HasValue))
        {
            return BillErrors.SourceInvalid;
        }

        var lots = await LoadLotsAsync(shop.Id, supplier.Id, ids, ct);
        if (lots.IsError)
        {
            return lots.Errors;
        }

        var effect = ResolvePayableEffect(shop, original, lots.Value);
        if (effect.IsError)
        {
            return effect.Errors;
        }

        if (await CheckLineReferencesAsync(shop.Id, request.Lines, lots.Value, ct) is { } invalid)
        {
            return invalid;
        }

        var draft = SupplierBillAssembler.Assemble(
            request,
            shop,
            supplier,
            original,
            bookingDate,
            effect.Value,
            lots.Value);
        return draft.IsError ? draft.Errors : new SupplierBillBooking(draft.Value, supplier, original, lots.Value);
    }

    private async Task<ErrorOr<IReadOnlyList<PurchaseReceiptValue>>> LoadLotsAsync(
        Guid shopId, Guid supplierId, Guid[] ids, CancellationToken ct)
    {
        if (ids.Length == 0)
        {
            return Array.Empty<PurchaseReceiptValue>();
        }

        var loaded = await bills.GetReceiptLotsAsync(shopId, ids, ct);
        if (loaded.Count != ids.Length || loaded.Any(lot => lot.Unavailable))
        {
            return Errors.SupplierBill.LotNotFound;
        }

        if (loaded.Any(lot => lot.Receipt.SupplierId != supplierId))
        {
            return Errors.SupplierBill.LotSupplierMismatch;
        }

        if (loaded.Any(lot => lot.Receipt.SupplierBillId.HasValue))
        {
            return BillErrors.LotAlreadyBilled;
        }

        return loaded.Select(lot => lot.Receipt).ToArray();
    }

    private async Task<Error?> CheckLineReferencesAsync(
        Guid shopId, IReadOnlyList<SupplierBillLineRequest> lines, IReadOnlyList<PurchaseReceiptValue> lots, CancellationToken ct)
    {
        var byId = lots.ToDictionary(lot => lot.Id);
        var shippedBack = await ShippedBackQuantitiesAsync(shopId, lots, ct);
        var itemIds = lines.Select(line => line.ItemId).OfType<Guid>().Concat(lots.Select(lot => lot.ItemId)).Distinct().ToArray();
        var catalog = itemIds.Length == 0 ? [] : (await items.GetByIdsAsync(shopId, itemIds, ct)).ToDictionary(item => item.Id);
        if (catalog.Count != itemIds.Length)
        {
            return BillErrors.LineInvalid;
        }

        foreach (var line in lines.Where(line => line.ReceiptValueId.HasValue))
        {
            var lot = byId[line.ReceiptValueId!.Value];
            var unit = QuantityUnits.Resolve(line.Uqc)?.DocumentUnit ?? line.Uqc?.Trim().ToUpperInvariant();
            if (line.ServiceId.HasValue || line.ItemId.HasValue && line.ItemId != lot.ItemId ||
                !IsBillableQuantity(line.Quantity, lot, shippedBack.GetValueOrDefault(lot.Id)) ||
                unit != catalog[lot.ItemId].DocumentUnit)
            {
                return BillErrors.LineInvalid;
            }
        }

        var serviceIds = lines.Select(line => line.ServiceId).OfType<Guid>().Distinct().ToArray();
        if (serviceIds.Length > 0 && (await services.FindAsync(
                service => service.ShopId == shopId && serviceIds.Contains(service.Id), ct)).Count != serviceIds.Length)
        {
            return BillErrors.LineInvalid;
        }

        return null;
    }

    // An invoice may cover the whole receipt (goods shipped back later are settled by the supplier's credit note), or
    // only what the shop kept: a short bill, or one raised after part of the lot went back. It can never cover goods
    // that are neither on the receipt nor still held.
    private static bool IsBillableQuantity(decimal quantity, PurchaseReceiptValue lot, decimal shippedBack) =>
        quantity == lot.ReceivedQuantity
        || (quantity > 0m && quantity <= lot.ReceivedQuantity - shippedBack);

    private async Task<IReadOnlyDictionary<Guid, decimal>> ShippedBackQuantitiesAsync(
        Guid shopId, IReadOnlyList<PurchaseReceiptValue> lots, CancellationToken ct)
    {
        var returned = lots.Where(lot => lot.HasSupplierReturns).Select(lot => lot.Id).ToArray();
        return returned.Length == 0
            ? new Dictionary<Guid, decimal>()
            : await returns.GetShippedQuantitiesAsync(shopId, returned, ct);
    }

    private static ErrorOr<SupplierBillPayableEffect> ResolvePayableEffect(
        Shop shop, SupplierBill? original, IReadOnlyList<PurchaseReceiptValue> lots)
    {
        if (original is not null)
        {
            return original.PayableEffect == SupplierBillPayableEffect.Posted
                ? SupplierBillPayableEffect.Posted
                : SupplierBillPayableEffect.NotPosted;
        }

        var bases = lots.Select(lot => lot.PayableBasis).Distinct().ToArray();
        if (bases.Length > 1)
        {
            return Errors.SupplierBill.LotPayableBasisMismatch;
        }

        var basis = bases.Length == 0 ? shop.SupplierPayableBasis : bases[0];
        return basis == SupplierPayableBasis.SupplierBills ? SupplierBillPayableEffect.Posted : SupplierBillPayableEffect.NotPosted;
    }
}

internal sealed record SupplierBillBooking(
    SupplierBillDraft Draft, Supplier Supplier, SupplierBill? Original, IReadOnlyList<PurchaseReceiptValue> Lots);

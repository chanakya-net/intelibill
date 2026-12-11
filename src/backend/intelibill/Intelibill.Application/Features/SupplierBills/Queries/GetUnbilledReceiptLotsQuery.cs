using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.SupplierBills.Services;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.SupplierBills.Queries;

public sealed record GetUnbilledReceiptLotsQuery(
    Guid Actor, Guid Shop, Guid SupplierId, Guid? PurchaseOrderId, Guid? PurchaseOrderReceiptId,
    string? ReceiptValueIds = null, Guid? Cursor = null, int PageSize = 200);

public sealed record UnbilledLotPage(UnbilledReceiptLotDto[] Items, Guid? NextCursor);

public sealed class GetUnbilledReceiptLotsQueryHandler(
    IShopRepository shops, ISupplierBillRepository bills, IBusinessClock clock, ISupplierRepository suppliers)
{
#pragma warning disable CA1062 // An explicit null guard on query would change exception behavior.
    [LicenceAction(LicenceAction.History)]
    public async Task<ErrorOr<UnbilledLotPage>> HandleAsync(GetUnbilledReceiptLotsQuery query, CancellationToken ct)
    {
        if (await shops.VerifyAsync(query.Actor, query.Shop, ct) is { } denied)
        {
            return denied;
        }

        var shop = await shops.GetByIdAsync(query.Shop, ct);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        var supplier = await suppliers.GetByIdAsync(query.SupplierId, ct);
        if (supplier is null || supplier.ShopId != shop.Id)
        {
            return Errors.Supplier.SupplierNotFound;
        }

        var requested = query.ReceiptValueIds?.Split(',', StringSplitOptions.TrimEntries) ?? [];
        if (requested.Length > 200 || query.PageSize is < 1 or > 200 || requested.Any(id => !Guid.TryParse(id, out _)))
        {
            return Errors.SupplierBill.ListInvalid;
        }

        var ids = requested.Select(Guid.Parse).Distinct().ToArray();
        var size = ids.Length > 0 ? ids.Length : query.PageSize;
        var filter = new UnbilledLotFilter(query.PurchaseOrderId, query.PurchaseOrderReceiptId, ids, query.Cursor, size + 1);
        var lots = await bills.GetUnbilledLotsAsync(shop.Id, supplier.Id, filter, ct);
        var result = lots.Take(size).Select(lot => new UnbilledReceiptLotDto(
            lot.ReceiptValueId,
            lot.InventoryBatchId,
            lot.BatchNumber,
            lot.ItemId,
            lot.Description,
            lot.HsnSac,
            QuantityUnits.DocumentUnitFor(lot.UnitCode, lot.QuantityScale),
            lot.Quantity,
            lot.TotalCost,
            clock.GetBusinessDate(lot.ReceivedAt, shop.BusinessTimeZoneId),
            lot.PurchaseOrderId,
            lot.PurchaseOrderReceiptId)).ToArray();
        return new UnbilledLotPage(result, lots.Count > size ? result[^1].ReceiptValueId : null);
    }
#pragma warning restore CA1062
}

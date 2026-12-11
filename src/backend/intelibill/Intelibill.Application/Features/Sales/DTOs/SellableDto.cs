using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Sales.DTOs;

public enum SellableKind
{
    Goods,
    Service,
}

public sealed record SellableDto(
    SellableKind Kind,
    Guid? InventoryBatchId = null,
    string? Barcode = null,
    string? ItemName = null,
    string? BatchNumber = null,
    decimal? Quantity = null,
    decimal? SalesPrice = null,
    decimal? Mrp = null,
    decimal? TaxRatePercent = null,
    bool? TaxIncluded = null,
    bool? PurchaseTaxIncluded = null,
    DateOnly? ExpiryDate = null,
    Guid? ServiceId = null,
    string? Code = null,
    string? Name = null,
    string? Description = null,
    decimal? Price = null,
    string? HsnCode = null,
    string? Uom = null,
    int? QuantityScale = null,
    decimal? QuarantinedQuantity = null,
    decimal? AvailableQuantity = null,
    uint? Version = null,
    SellabilityDecision? Sellability = null,
    GstSupplyClass SupplyClass = GstSupplyClass.Taxable,
    Guid? ItemId = null,
    bool RequiresSalesGstReview = false)
{
#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public static SellableDto FromInventoryBatch(
        Guid inventoryBatchId,
        string barcode,
        string itemName,
        string batchNumber,
        decimal quantity,
        decimal salesPrice,
        decimal mrp,
        decimal taxRatePercent,
        bool taxIncluded,
        bool purchaseTaxIncluded,
        DateOnly? expiryDate,
        string? uom = null,
        int? quantityScale = null,
        string? hsnCode = null,
        GstSupplyClass supplyClass = GstSupplyClass.Taxable) =>
#pragma warning restore IB1004
        new(
            SellableKind.Goods,
            InventoryBatchId: inventoryBatchId,
            Barcode: barcode,
            ItemName: itemName,
            BatchNumber: batchNumber,
            Quantity: quantity,
            SalesPrice: salesPrice,
            Mrp: mrp,
            TaxRatePercent: taxRatePercent,
            TaxIncluded: taxIncluded,
            PurchaseTaxIncluded: purchaseTaxIncluded,
            ExpiryDate: expiryDate,
            HsnCode: hsnCode,
            Uom: uom,
            QuantityScale: quantityScale,
            SupplyClass: supplyClass);

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public static SellableDto FromService(
        Guid serviceId,
        string code,
        string name,
        string? description,
        decimal price,
        string? hsnCode,
        decimal taxRatePercent,
        bool taxIncluded,
        GstSupplyClass supplyClass = GstSupplyClass.Taxable) =>
#pragma warning restore IB1004
        new(
            SellableKind.Service,
            ServiceId: serviceId,
            Code: code,
            Name: name,
            Description: description,
            Price: price,
            HsnCode: hsnCode,
            TaxRatePercent: taxRatePercent,
            TaxIncluded: taxIncluded,
            SupplyClass: supplyClass);
}

using System.Text.Json.Serialization;
using Intelibill.Domain.Enums;
using Intelibill.Application.Features.Tills;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;

public sealed record SyncOfflineSalesCommand(
    Guid ActorUserId,
    Guid ShopId,
    string DeviceId,
    IReadOnlyList<OfflineSaleSyncCommand> Sales);

public sealed record OfflineSaleSyncCommand(
    string ClientSaleId,
    string InvoiceNumber,
    DateTimeOffset SoldAt,
    Guid? CustomerId,
    string? CustomerName,
    string? CustomerPhone,
    PaymentMethod PaymentMethod,
    decimal PaidAmount,
    decimal DueAmount,
    decimal SubtotalBeforeDiscount,
    decimal TotalBeforeDiscount,
    decimal TotalDiscountAmount,
    decimal TotalTaxAmount,
    decimal TotalAmount,
    InstantDiscountType SaleDiscountOverrideType,
    decimal SaleDiscountOverrideValue,
    Guid? ConfiguredSaleRuleId,
    DiscountRuleType? ConfiguredSaleRuleType,
    decimal? ConfiguredSaleRulePercentage,
    decimal? ConfiguredSaleRuleThresholdAmount,
    IReadOnlyList<OfflineSaleSyncLineCommand> Items,
    // The arithmetic contract the amounts were frozen under; anything but the current version is held for review.
    int? CalculationVersion = null,
    // The user signed in when the invoice was issued; an invoice without it is held for review.
    Guid? IssuedByUserId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TillPostingContext? Till = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<TenderLine>? TenderLines = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? TillBusinessDate = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? TillCashierId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FrozenLicenceEvidence? LicenceEvidence = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FrozenOfflineReceipt? FrozenReceipt = null);

public sealed record OfflineSaleSyncLineCommand(
    string Barcode,
    string BatchNumber,
    string ItemName,
    decimal Quantity,
    decimal CostPrice,
    decimal SalesPrice,
    decimal Mrp,
    decimal TaxRatePercent,
    bool IsPriceIncludingTax,
    Guid InventoryBatchId,
    decimal PreTaxAmountBeforeDiscount,
    decimal ItemDiscountAmount,
    decimal SaleDiscountAmount,
    decimal TaxableAmount,
    decimal TaxAmount,
    decimal TotalAmount,
    Guid? ConfiguredBatchRuleId,
    decimal? ConfiguredBatchRulePercentage,
    InstantDiscountType ItemDiscountOverrideType,
    decimal ItemDiscountOverrideValue,
    string? HsnCode,
    string LineType = "Goods",
    Guid? ServiceId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] OfflineExpiryLineEvidence? ExpiryEvidence = null)
{
    public bool IsServiceLine => string.Equals(LineType, "Service", StringComparison.OrdinalIgnoreCase);

    public OfflineSaleSyncLineCommand NormalizeForSubmission(FrozenOfflineReceipt? receipt) =>
        receipt is null
            ? this with { LineType = nameof(SaleLineType.Goods), ServiceId = null }
            : this with { LineType = LineType ?? nameof(SaleLineType.Goods) };
}

public sealed record OfflineExpiryLineEvidence(
    Guid EvidenceId,
    long CatalogVersion,
    long PolicyVersion,
    DateOnly BusinessDate,
    DateOnly? ExpiryDate,
    string DecisionCode);

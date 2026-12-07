using System.Text.Json.Serialization;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.ValueObjects;

/// <summary>A merchant's commercial evidence for a shipment returned to a supplier.</summary>
public sealed record IssuedPurchaseDebitNoteSnapshot(
    int SnapshotVersion,
    string Number,
    DateOnly BusinessDate,
    string ShopName,
    string? ShopGstin,
    string? ShopStateCode,
    [property: JsonConverter(typeof(JsonStringEnumConverter<TaxRegime>))] TaxRegime ShopTaxRegime,
    string SupplierName,
    string? SupplierGstin,
    string? SupplierStateCode,
    [property: JsonConverter(typeof(JsonStringEnumConverter<SupplierRegistrationType>))] SupplierRegistrationType SupplierRegistrationType,
    string Reason,
    IReadOnlyList<PurchaseDebitNoteLine> Lines,
    decimal Total)
{
    public const int CurrentVersion = 1;
}

public sealed record PurchaseDebitNoteLine(
    Guid ReturnLineId,
    Guid ReceiptValueId,
    string Description,
    string? HsnSac,
    string Uqc,
    decimal Quantity,
    Guid? OriginalBillId,
    string? OriginalDocumentNumber,
    DateOnly? OriginalDocumentDate,
    decimal TaxableValue,
    decimal RatePercent,
    decimal CessRatePercent,
    decimal Igst,
    decimal Cgst,
    decimal SgstUtgst,
    decimal Cess,
    decimal Total,
    bool ReverseCharge);

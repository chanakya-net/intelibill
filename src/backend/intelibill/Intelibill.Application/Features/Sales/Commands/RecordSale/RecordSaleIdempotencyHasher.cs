using Intelibill.Application.Features.Expiry;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Intelibill.Domain.Enums;
using Intelibill.Application.Features.Tills;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Sales.Commands.RecordSale;

internal static class RecordSaleIdempotencyHasher
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    internal static string ComputeHash(RecordSaleCommand command)
    {
        var saleDiscount = command.SaleDiscount ?? new InstantDiscount(InstantDiscountType.None, 0m);
        var payload = new RecordSaleIdempotencyPayload(
            command.ShopId,
            command.ActorUserId,
            command.CustomerId,
            Normalize(command.CustomerName),
            Normalize(command.CustomerPhone),
            command.PaymentMethod,
            command.PaidAmount,
            command.DueAmount,
            saleDiscount.Type,
            saleDiscount.Value,
            command.CreditNoteAppliedAmount,
            command.CreditNoteRedemptions is { Count: > 0 }
                ? command.CreditNoteRedemptions.Select(redemption =>
                    new RecordSaleCreditNoteRedemptionIdempotencyPayload(
                        Normalize(redemption.Code),
                        redemption.Amount)).ToList()
                : [],
            command.CreditNoteCustomerMismatchConfirmed,
            command.Items.Select(item =>
            {
                var itemDiscount = item.ItemDiscount ?? new InstantDiscount(InstantDiscountType.None, 0m);
                return new RecordSaleItemIdempotencyPayload(
                    (int)item.LineType,
                    item.ServiceId,
                    item.Barcode,
                    item.BatchNumber,
                    item.ItemName,
                    item.Quantity,
                    item.CostPrice,
                    item.SalesPrice,
                    item.Mrp,
                    item.TaxRatePercent,
                    item.IsPriceIncludingTax,
                    item.InventoryBatchId,
                    itemDiscount.Type,
                    itemDiscount.Value,
                    item.ClientLineKey,
                    Normalize(item.HsnCode));
            }).ToList(),
            Normalize(command.PlaceOfSupplyStateCode),
            command.CreditOverride is null
                ? null
                : new RecordSaleCreditOverrideIdempotencyPayload(
                    Normalize(command.CreditOverride.Reason),
                    command.CreditOverride.ObservedExposure),
            command.Till is null ? null : command.Till with { OverrideReason = Normalize(command.Till.OverrideReason) },
            command.TenderLines?.Select(
                line => line is null ? null! : line with { ExternalReference = Normalize(line.ExternalReference) }).ToArray(),
            command.ExpiryApprovals?.Select(x => x is null ? null! : x with { Reason = Normalize(x.Reason)! }).ToArray(),
            command.ExpectedTaxProfileRevision,
            command.ExpectedTaxProfileRevision.HasValue ? 2 : null);

        var json = JsonSerializer.Serialize(payload, SerializerOptions);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        return Convert.ToHexString(hash);
    }

    private static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

internal sealed record RecordSaleIdempotencyPayload(
    Guid ShopId,
    Guid ActorUserId,
    Guid? CustomerId,
    string? CustomerName,
    string? CustomerPhone,
    PaymentMethod PaymentMethod,
    decimal PaidAmount,
    decimal DueAmount,
    InstantDiscountType SaleDiscountType,
    decimal SaleDiscountValue,
    decimal CreditNoteAppliedAmount,
    IReadOnlyList<RecordSaleCreditNoteRedemptionIdempotencyPayload> CreditNoteRedemptions,
    bool CreditNoteCustomerMismatchConfirmed,
    IReadOnlyList<RecordSaleItemIdempotencyPayload> Items,
    // Omitted when absent so requests that predate it keep their hash.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PlaceOfSupplyStateCode = null,
    // Omitted when absent, like the place of supply; an approved override is part of the request.
    [property: JsonIgnore(Condition = JsonIgnoreCondition
        .WhenWritingNull)] RecordSaleCreditOverrideIdempotencyPayload? CreditOverride = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TillPostingContext? Till = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<TenderLine>? TenderLines = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ExpiryApprovalRequest>? ExpiryApprovals = null,
    // Omitted when absent so pre-revision clients keep their exact hash; versioned once supplied.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ExpectedTaxProfileRevision = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? PayloadVersion = null);

internal sealed record RecordSaleCreditOverrideIdempotencyPayload(
    string? Reason,
    decimal ObservedExposure);


internal sealed record RecordSaleItemIdempotencyPayload(
    int LineType,
    Guid? ServiceId,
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
    InstantDiscountType ItemDiscountType,
    decimal ItemDiscountValue,
    string? ClientLineKey,
    string? HsnCode);

internal sealed record RecordSaleCreditNoteRedemptionIdempotencyPayload(
    string? Code,
    decimal Amount);

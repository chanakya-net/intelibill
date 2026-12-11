using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Entities;

public sealed class SupplierBillLine : BaseEntity
{
    public const int MaxDescriptionLength = 200;
    private const decimal MaxQuantity = 99_999_999_999.999m;

    public Guid ShopId { get; private set; }
    public Guid SupplierBillId { get; private set; }
    public int LineNumber { get; private set; }
    public Guid? ItemId { get; private set; }
    public Guid? ServiceId { get; private set; }
    public string Description { get; private set; } = string.Empty;
    public string HsnSac { get; private set; } = string.Empty;
    public string Uqc { get; private set; } = string.Empty;
    public decimal Quantity { get; private set; }
    public GstSupplyClass SupplyClass { get; private set; }
    public decimal TaxableValue { get; private set; }
    public decimal RatePercent { get; private set; }
    public decimal CessRatePercent { get; private set; }
    public decimal Igst { get; private set; }
    public decimal Cgst { get; private set; }
    public decimal SgstUtgst { get; private set; }
    public bool IsUtgst { get; private set; }
    public decimal Cess { get; private set; }
    public decimal LineTotal { get; private set; }
    public ItcEligibility ItcEligibility { get; private set; }
    public ItcNature ItcNature { get; private set; }
    public decimal ItcIgst { get; private set; }
    public decimal ItcCgst { get; private set; }
    public decimal ItcSgstUtgst { get; private set; }
    public decimal ItcCess { get; private set; }
    public Guid? ReceiptValueId { get; private set; }

    private SupplierBillLine() { }

    internal static ErrorOr<SupplierBillLine> Create(
        SupplierBill bill,
        int lineNumber,
        SupplierBillLineInput input,
        bool localTaxIsUtgst)
    {
        var hsn = HsnCode.Normalize(input.HsnSac);
        var unit = input.Uqc?.Trim().ToUpperInvariant();
        var validation = Validate(bill, input, hsn, unit);
        if (validation.IsError)
        {
            return validation.Errors;
        }

        var eligibility = GstInwardDocumentFacts.ResolveItcEligibility(
            bill.RecipientTaxRegime, bill.SupplierRegistrationType, bill.ReverseCharge, input.ItcEligibility);
        var itc = eligibility is ItcEligibility.Eligible ? input.Tax : default;
        return new SupplierBillLine
        {
            ShopId = bill.ShopId,
            SupplierBillId = bill.Id,
            LineNumber = lineNumber,
            ItemId = input.ItemId,
            ServiceId = input.ServiceId,
            Description = input.Description.Trim(),
            HsnSac = hsn!,
            Uqc = unit!,
            Quantity = input.Quantity,
            SupplyClass = input.SupplyClass,
            TaxableValue = input.TaxableValue,
            RatePercent = input.RatePercent,
            CessRatePercent = input.CessRatePercent,
            Igst = input.Tax.Igst,
            Cgst = input.Tax.Cgst,
            SgstUtgst = input.Tax.SgstUtgst,
            IsUtgst = localTaxIsUtgst,
            Cess = input.Tax.Cess,
            LineTotal = input.TaxableValue + (bill.ReverseCharge ? 0m : input.Tax.Total),
            ItcEligibility = eligibility,
            ItcNature = input.ItcNature,
            ItcIgst = itc.Igst,
            ItcCgst = itc.Cgst,
            ItcSgstUtgst = itc.SgstUtgst,
            ItcCess = itc.Cess,
            ReceiptValueId = input.ReceiptValueId,
            CreatedAt = bill.CreatedAt,
        };
    }

    private static ErrorOr<Success> Validate(SupplierBill bill, SupplierBillLineInput input, string? hsn, string? unit)
    {
        if (input.Description?.Trim() is not { Length: >= 1 and <= MaxDescriptionLength }
            || !IsValidHsnAndUnit(input, hsn, unit)
            || input.Quantity is <= 0m or > MaxQuantity
            || decimal.Round(input.Quantity, QuantityUnits.MaxScale) != input.Quantity
            || !GstInwardDocumentFacts.IsMoney(input.TaxableValue)
            || !Enum.IsDefined(input.SupplyClass)
            || !Enum.IsDefined(input.ItcEligibility)
            || !Enum.IsDefined(input.ItcNature))
        {
            return Errors.SupplierBill.LineInvalid;
        }

        if (!GstInwardDocumentFacts.IsRateValid(input.RatePercent, input.CessRatePercent))
        {
            return Errors.SupplierBill.RateInvalid;
        }

        if (!GstInwardDocumentFacts.HasValidTaxComponents(
                input.SupplyClass, bill.IsInterstate, input.RatePercent, input.CessRatePercent, input.Tax))
        {
            return Errors.SupplierBill.TaxComponentsInvalid;
        }

        if (!GstInwardDocumentFacts.IsSupplierTaxAllowed(bill.SupplierRegistrationType, bill.ReverseCharge)
            && (input.Tax.Total != 0m || input.RatePercent != 0m || input.CessRatePercent != 0m))
        {
            return Errors.SupplierBill.TaxNotAllowedForSupplier;
        }

        if (!GstInwardDocumentFacts.IsTaxWithinTolerance(input.TaxableValue, input.RatePercent, input.CessRatePercent, input.Tax))
        {
            return Errors.SupplierBill.TaxOverrideOutOfTolerance;
        }

        return Result.Success;
    }

    private static bool IsValidHsnAndUnit(SupplierBillLineInput input, string? hsn, string? unit)
    {
        if (!HsnCode.IsWellFormed(hsn)
            || (input.ItemId is not null && input.ServiceId is not null)
            || (input.ReceiptValueId is not null && input.ItemId is null))
        {
            return false;
        }

        var isServiceCode = hsn is { Length: 6 } && hsn.StartsWith("99", StringComparison.Ordinal);
        if (isServiceCode || input.ServiceId is not null || unit == "NA")
        {
            return isServiceCode && unit == "NA" && input.ItemId is null && input.ReceiptValueId is null;
        }

        return unit is "OTH" || QuantityUnits.All.Any(quantityUnit => quantityUnit.DocumentUnit == unit);
    }
}

using Intelibill.Domain.Enums;

namespace Intelibill.Domain.ValueObjects;

public sealed record ExpenseGstInput(
    Guid? SupplierId,
    string SupplierName,
    string? SupplierGstin,
    string? SupplierStateCode,
    SupplierRegistrationType SupplierRegistrationType,
    string BillNumber,
    DateOnly BillDate,
    string HsnSac,
    TaxRegime RecipientTaxRegime,
    string? RecipientGstin,
    string RecipientStateCode,
    string? PlaceOfSupplyStateCode,
    bool ReverseCharge,
    GstSupplyClass SupplyClass,
    decimal TaxableValue,
    decimal RatePercent,
    decimal CessRatePercent,
    GstInwardTaxAmounts Tax,
    ItcEligibility ItcEligibility,
    ItcNature ItcNature = ItcNature.InputServices,
    string? ExternalSelfInvoiceNumber = null,
    DateOnly? ExternalSelfInvoiceDate = null);

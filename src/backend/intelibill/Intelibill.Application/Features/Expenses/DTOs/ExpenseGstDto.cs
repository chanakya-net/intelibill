using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Expenses.DTOs;

public sealed record ExpenseGstDto(
    Guid? SupplierId,
    string SupplierName,
    string? SupplierGstin,
    string? SupplierStateCode,
    SupplierRegistrationType SupplierRegistrationType,
    string BillNumber,
    DateOnly BillDate,
    string HsnSac,
    string PlaceOfSupplyStateCode,
    bool IsInterstate,
    bool IsUtgst,
    bool ReverseCharge,
    GstSupplyClass SupplyClass,
    decimal TaxableValue,
    decimal RatePercent,
    decimal CessRatePercent,
    decimal TaxOverride,
    decimal Igst,
    decimal Cgst,
    decimal SgstUtgst,
    decimal Cess,
    ItcEligibility ItcEligibility,
    ItcNature ItcNature,
    string? ExternalSelfInvoiceNumber,
    DateOnly? ExternalSelfInvoiceDate);

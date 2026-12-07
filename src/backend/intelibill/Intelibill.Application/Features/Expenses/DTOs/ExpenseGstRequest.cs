using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Expenses.DTOs;

public sealed record ExpenseGstRequest(
    string BillNumber,
    DateOnly BillDate,
    string HsnSac,
    bool ReverseCharge,
    GstSupplyClass SupplyClass,
    decimal TaxableValue,
    decimal RatePercent,
    ItcEligibility ItcEligibility,
    Guid? SupplierId = null,
    string? SupplierName = null,
    string? SupplierGstin = null,
    string? SupplierStateCode = null,
    SupplierRegistrationType? SupplierRegistrationType = null,
    string? PlaceOfSupplyStateCode = null,
    decimal CessRatePercent = 0m,
    decimal? TaxOverride = null,
    ItcNature ItcNature = ItcNature.InputServices,
    string? ExternalSelfInvoiceNumber = null,
    DateOnly? ExternalSelfInvoiceDate = null)
{
    public override string ToString() => nameof(ExpenseGstRequest);
}

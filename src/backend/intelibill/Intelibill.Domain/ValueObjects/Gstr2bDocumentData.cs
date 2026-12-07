using Intelibill.Domain.Enums;

namespace Intelibill.Domain.ValueObjects;

public sealed record Gstr2bDocumentData(
    Gstr2bSection Section,
    Gstr2bDocumentKind DocumentKind,
    string? SupplierGstin,
    string? SupplierTradeName,
    string? SupplierFilingPeriod,
    DateOnly? SupplierFiledOn,
    string DocumentNumber,
    DateOnly DocumentDate,
    string? OriginalDocumentNumber,
    DateOnly? OriginalDocumentDate,
    decimal DocumentValue,
    string? PlaceOfSupplyStateCode,
    bool ReverseCharge,
    Gstr2bItcAvailability ItcAvailability,
    string? ItcUnavailableReason,
    Gstr2bAmounts Amounts,
    string? SourceType,
    string? Irn);

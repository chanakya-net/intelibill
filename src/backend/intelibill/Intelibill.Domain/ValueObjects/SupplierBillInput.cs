using Intelibill.Domain.Enums;

namespace Intelibill.Domain.ValueObjects;

public sealed record SupplierBillInput(
    SupplierBillDocumentType DocumentType,
    SupplierBillSource Source,
    string SupplierDocumentNumber,
    DateOnly SupplierDocumentDate,
    DateOnly BookingDate,
    GstReturnMonth ReturnMonth,
    TaxRegime RecipientTaxRegime,
    string? RecipientGstin,
    string RecipientStateCode,
    string? PlaceOfSupplyStateCode,
    bool ReverseCharge,
    decimal RoundOff,
    decimal DocumentTotal,
    string? Notes,
    SupplierBillPayableEffect PayableEffect = SupplierBillPayableEffect.NotPosted,
    Guid? SupplierReturnId = null,
    string? ExternalSelfInvoiceNumber = null,
    DateOnly? ExternalSelfInvoiceDate = null);

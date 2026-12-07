using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.SupplierBills;

public sealed record SupplierBillRequest(
    Guid SupplierId,
    SupplierBillDocumentType DocumentType,
    string SupplierDocumentNumber,
    DateOnly SupplierDocumentDate,
    DateOnly? BookingDate,
    string? PlaceOfSupplyStateCode,
    bool ReverseCharge,
    Guid? OriginalBillId,
    decimal RoundOff,
    decimal DocumentTotal,
    string? Notes,
    IReadOnlyList<SupplierBillLineRequest> Lines,
    string? ExternalSelfInvoiceNumber = null,
    DateOnly? ExternalSelfInvoiceDate = null,
    string? OperationKey = null);

public sealed record SupplierBillLineRequest(
    Guid? ReceiptValueId,
    Guid? ItemId,
    Guid? ServiceId,
    string Description,
    string HsnSac,
    string Uqc,
    decimal Quantity,
    GstSupplyClass SupplyClass,
    decimal TaxableValue,
    decimal RatePercent,
    decimal CessRatePercent,
    decimal? TaxOverride,
    ItcEligibility ItcEligibility,
    ItcNature ItcNature);

public sealed record SupplierBillVoidRequest(string Reason, string OperationKey);

public sealed record SupplierBillListRequest(
    Guid? SupplierId,
    SupplierBillStatus? Status,
    DateOnly? FromDate,
    DateOnly? ToDate,
    SupplierBillDocumentType? DocumentType,
    string? Cursor,
    int PageSize = 20);

public sealed record SupplierBillResultDto(Guid Id);

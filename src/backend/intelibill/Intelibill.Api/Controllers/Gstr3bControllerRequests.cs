namespace Intelibill.Api.Controllers;

public sealed record RecordGstr3bAdjustmentRequest(
    string? OperationId, string? Row, string? Basis, decimal? TaxableValue,
    decimal Igst, decimal Cgst, decimal Sgst, decimal Cess, string? Reason,
    Guid? RcmDocumentId = null, string? OffsetReference = null);

public sealed record ReverseGstr3bAdjustmentRequest(string? OperationId, string? Reason);

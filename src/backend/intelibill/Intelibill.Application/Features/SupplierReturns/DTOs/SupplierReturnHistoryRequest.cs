namespace Intelibill.Application.Features.SupplierReturns.DTOs;

public sealed record SupplierReturnHistoryRequest(
    Guid? SupplierId = null,
    Guid? ReceiptValueId = null,
    string? Status = null,
    string? Search = null,
    int Page = 1,
    int PageSize = 20);

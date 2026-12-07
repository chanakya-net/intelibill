using Intelibill.Domain.Enums;

namespace Intelibill.Application.Common.Gst;

public interface ISupplierGstDocumentGuard
{
    /// <summary>Holds the GST document's lock through the active transaction before checking the other origin.</summary>
    Task<bool> LockAndCheckOtherOriginAsync(
        Guid shopId,
        string? supplierGstin,
        DateOnly fiscalYearStart,
        string documentNumberKey,
        GstInwardDocSource origin,
        CancellationToken ct);

    /// <summary>Also checks active expenses, excluding the expense being corrected.</summary>
    Task<bool> LockAndCheckExpenseAsync(
        Guid shopId,
        string? supplierGstin,
        DateOnly fiscalYearStart,
        string documentNumberKey,
        Guid? replacedExpenseId,
        CancellationToken ct);
}

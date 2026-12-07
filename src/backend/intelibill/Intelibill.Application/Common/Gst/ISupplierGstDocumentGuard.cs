using Intelibill.Domain.Enums;

namespace Intelibill.Application.Common.Gst;

public interface ISupplierGstDocumentGuard
{
    /// <summary>
    /// Holds the GST document's lock through the active transaction, then checks whether a live GST expense uses
    /// the number. Expenses are always invoices, so only a bill that is an invoice can collide with one.
    /// </summary>
    Task<bool> LockAndCheckExpenseForBillAsync(
        Guid shopId,
        string? supplierGstin,
        DateOnly fiscalYearStart,
        string documentNumberKey,
        SupplierBillDocumentType documentType,
        CancellationToken ct);

    /// <summary>
    /// Checks active invoice bills and active expenses, excluding the expense being corrected. An expense is always
    /// an invoice, so a supplier's debit or credit note with the same number is a different document.
    /// </summary>
    Task<bool> LockAndCheckExpenseAsync(
        Guid shopId,
        string? supplierGstin,
        DateOnly fiscalYearStart,
        string documentNumberKey,
        Guid? replacedExpenseId,
        CancellationToken ct);
}

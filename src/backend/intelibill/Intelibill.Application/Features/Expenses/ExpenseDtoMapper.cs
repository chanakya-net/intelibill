using Intelibill.Application.Features.Expenses.DTOs;
using Intelibill.Domain.Entities;

namespace Intelibill.Application.Features.Expenses;

internal static class ExpenseDtoMapper
{
    internal static ExpenseDto Map(Expense expense, string categoryName, ExpenseGstDetail? detail) =>
        new(
            expense.Id,
            expense.ShopId,
            expense.CategoryId,
            categoryName,
            expense.Amount,
            expense.PaidTo,
            expense.Description,
            expense.ExpenseDate,
            expense.ActorUserId,
            expense.IsVoided,
            expense.OriginalExpenseId,
            expense.SupplierLedgerEntryId,
            expense.CreatedAt,
            expense.Treatment,
            expense.SettlementEvidence,
            detail is null ? null : MapGst(detail));

    private static ExpenseGstDto MapGst(ExpenseGstDetail detail) =>
        new(
            detail.SupplierId,
            detail.SupplierName,
            detail.SupplierGstin,
            detail.SupplierStateCode,
            detail.SupplierRegistrationType,
            detail.BillNumber,
            detail.BillDate,
            detail.HsnSac,
            detail.PlaceOfSupplyStateCode,
            detail.IsInterstate,
            detail.IsUtgst,
            detail.ReverseCharge,
            detail.SupplyClass,
            detail.TaxableValue,
            detail.RatePercent,
            detail.CessRatePercent,
            detail.Igst + detail.Cgst + detail.SgstUtgst,
            detail.Igst,
            detail.Cgst,
            detail.SgstUtgst,
            detail.Cess,
            detail.ItcEligibility,
            detail.ItcNature,
            detail.ExternalSelfInvoiceNumber,
            detail.ExternalSelfInvoiceDate);
}

using GstStateCodes = Intelibill.Domain.Common.GstStateCodes;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.Exports;

public sealed partial class TallySupplementalVouchers
{
    private async Task<ErrorOr<Success>> ReadExpensesAsync(SourceWindow window, ReadBudget budget, VoucherCollector vouchers)
    {
        var expenses = await budget.LoadAsync(db.Expenses.Where(expense => expense.ShopId == window.ShopId
            && expense.ExpenseDate >= window.From && expense.ExpenseDate <= window.To
            && expense.Treatment != ExpenseTreatment.SupplierSettlement));
        if (budget.Exceeded)
        {
            return budget.LimitError;
        }

        foreach (var expense in expenses.Where(expense => expense.IsVoided))
        {
            vouchers.Voided.Add(expense.Id.ToString("D"));
        }

        var active = expenses.Where(expense => !expense.IsVoided).ToArray();
        if (active.Length == 0)
        {
            return Result.Success;
        }

        var ids = active.Select(expense => expense.Id).ToArray();
        var categoryIds = active.Select(expense => expense.CategoryId).Distinct().ToArray();
        var categories = await budget.LoadAsync(db.ExpenseCategories.Where(category => category.ShopId == window.ShopId
            && categoryIds.Contains(category.Id)).Select(category => new { category.Id, category.Name }), row => row.Id);
        var details = await budget.LoadAsync(db.ExpenseGstDetails.Where(detail => detail.ShopId == window.ShopId
            && ids.Contains(detail.ExpenseId)));
        var history = await ReadExpenseHistoryAsync(window.ShopId, expenses, active, budget);
        var bankIds = history.Values.Select(expense => expense.SettlementEvidence?.Tender?.BankAccountId);
        var banks = await ReadBanksAsync(window.ShopId, bankIds, budget);
        if (budget.Exceeded)
        {
            return budget.LimitError;
        }

        foreach (var original in history.Values.Where(original => original.IsVoided))
        {
            vouchers.Voided.Add(original.Id.ToString("D"));
        }

        var categoryNames = categories.ToDictionary(category => category.Id, category => category.Name);
        var gstByExpense = details.ToDictionary(detail => detail.ExpenseId);
        foreach (var expense in active.OrderBy(expense => expense.Id))
        {
            if (!categoryNames.TryGetValue(expense.CategoryId, out var category))
            {
                return Errors.Export.VoucherInvalid(Number("EXP", expense.Id), "the expense category was not found");
            }

            var funding = ExpenseFunding(expense, history, banks, vouchers.Ledgers);
            if (funding.IsError)
            {
                return funding.Errors;
            }

            vouchers.Rows.Add(BuildExpenseVoucher(expense, category, gstByExpense.GetValueOrDefault(expense.Id),
                funding.Value, vouchers.Ledgers));
        }

        return Result.Success;
    }

    private async Task<Dictionary<Guid, Expense>> ReadExpenseHistoryAsync(
        Guid shopId,
        IReadOnlyList<Expense> period,
        IEnumerable<Expense> active,
        ReadBudget budget)
    {
        var parents = active.Select(expense => expense.OriginalExpenseId).OfType<Guid>().Distinct().ToArray();
        var history = period.ToDictionary(expense => expense.Id);
        if (parents.Length == 0)
        {
            return history;
        }

        var known = history.Keys.ToArray();
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var earlier = await budget.LoadAsync(db.Expenses.FromSql($"""
            WITH RECURSIVE expense_history AS (
                SELECT id, original_expense_id FROM expenses WHERE shop_id = {shopId} AND id = ANY({parents})
                UNION
                SELECT e.id, e.original_expense_id FROM expenses e
                JOIN expense_history h ON e.id = h.original_expense_id
                WHERE e.shop_id = {shopId}
            )
            SELECT e.* FROM expenses e JOIN expense_history h ON e.id = h.id
            WHERE e.shop_id = {shopId} AND NOT (e.id = ANY({known}))
            """));
        foreach (var expense in earlier)
        {
            history.Add(expense.Id, expense);
        }

        return history;
    }

    private static AccountingVoucher BuildExpenseVoucher(
        Expense expense,
        string category,
        ExpenseGstDetail? gst,
        List<AccountingVoucherLine> lines,
        TallyLedgerResolver ledgers)
    {
        var categoryLedger = ledgers.Ledger("ExpenseCategory", expense.CategoryId.ToString("D"), category, "Indirect Expenses");
        if (gst is null)
        {
            lines.Add(new AccountingVoucherLine(categoryLedger, expense.Amount, true));
        }
        else
        {
            AddExpenseTax(ledgers, lines, categoryLedger, gst);
        }

        var narration = string.IsNullOrWhiteSpace(expense.Description) ? expense.PaidTo : $"{expense.PaidTo} — {expense.Description}";
        return Voucher((expense.Id.ToString("D"), Number("EXP", expense.Id), "Payment", expense.ExpenseDate),
            lines, narration, gst?.BillNumber, gst?.BillDate) with
        {
            Gst = gst is null ? null : new AccountingVoucherGst(
                gst.RecipientGstin,
                GstStateCodes.Find(gst.RecipientStateCode)?.Name,
                gst.SupplierName,
                gst.SupplierGstin,
                GstStateCodes.Find(gst.SupplierStateCode)?.Name,
                GstStateCodes.Find(gst.PlaceOfSupplyStateCode)?.Name)
            {
                PartyRegistrationType = gst.SupplierRegistrationType.ToString(),
            },
        };
    }

    private static void AddExpenseTax(
        TallyLedgerResolver ledgers,
        List<AccountingVoucherLine> lines,
        string category,
        ExpenseGstDetail gst)
    {
        var eligible = gst.ItcEligibility == ItcEligibility.Eligible;
        var components = TaxComponents((gst.RatePercent, gst.CessRatePercent), gst.Igst, gst.Cgst, gst.SgstUtgst, gst.Cess, gst.IsUtgst);
        var amount = eligible ? gst.TaxableValue : gst.TaxableValue + gst.Igst + gst.Cgst + gst.SgstUtgst + gst.Cess;
        if (amount > 0m)
        {
            lines.Add(new AccountingVoucherLine(category, amount, true));
        }

        AddInputTax(ledgers, lines, new InwardTaxPosting(components, eligible, gst.ReverseCharge), true);
    }
}

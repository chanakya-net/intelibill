using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Infrastructure.Services.Exports;

public sealed partial class TallySupplementalVouchers
{
    private static ErrorOr<List<AccountingVoucherLine>> ExpenseFunding(
        Expense expense,
        IReadOnlyDictionary<Guid, Expense> history,
        IReadOnlyDictionary<Guid, BankLedgerSource> banks,
        TallyLedgerResolver ledgers)
    {
        var chain = ExpenseChain(expense, history);
        if (chain.IsError)
        {
            return chain.Errors;
        }

        var totals = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var lastAmount = 0m;
        foreach (var row in chain.Value)
        {
            var difference = row.Amount - lastAmount;
            var ledger = ExpenseFundingLedger(row, difference, totals, banks, ledgers);
            if (ledger.IsError)
            {
                return ledger.Errors;
            }

            if (difference != 0m)
            {
                var newTotal = totals.GetValueOrDefault(ledger.Value) + difference;
                if (newTotal == 0m)
                {
                    totals.Remove(ledger.Value);
                }
                else
                {
                    totals[ledger.Value] = newTotal;
                }
            }

            lastAmount = row.Amount;
        }

        return totals.Select(v => new AccountingVoucherLine(v.Key, Math.Abs(v.Value), v.Value < 0m)).ToList();
    }

    private static ErrorOr<Stack<Expense>> ExpenseChain(Expense expense, IReadOnlyDictionary<Guid, Expense> history)
    {
        var seen = new HashSet<Guid>();
        var chain = new Stack<Expense>();
        var current = expense;
        while (seen.Add(current.Id))
        {
            chain.Push(current);
            if (current.OriginalExpenseId is not { } previous)
            {
                return chain;
            }

            if (!history.TryGetValue(previous, out var parent))
            {
                break;
            }

            current = parent;
        }

        return Errors.Export.VoucherInvalid(Number("EXP", expense.Id), "its original expense history is incomplete");
    }

    private static ErrorOr<string> ExpenseFundingLedger(
        Expense expense,
        decimal delta,
        IReadOnlyDictionary<string, decimal> existing,
        IReadOnlyDictionary<Guid, BankLedgerSource> banks,
        TallyLedgerResolver ledgers)
    {
        if (expense.SettlementEvidence is { Tender: { } tender } evidence)
        {
            // A correction records only the extra payment or money returned, even though its amount is the new total.
            var expected = evidence.Disposition == TillSettlementDisposition.MoneyReceived ? -delta : delta;
            var number = Number("EXP", expense.Id);
            if (tender.AppliedAmount != expected)
            {
                return Errors.Export.VoucherInvalid(number, "the recorded tender differs from the expense payment or correction");
            }

            return TenderLedger(ledgers, tender.Method, tender.BankAccountId, banks, "Expense", number);
        }

        if (existing.Count == 1)
        {
            return existing.Keys.Single();
        }

        var fallback = ledgers.Mapping("ExpenseUnpaidSource", "");
        return fallback is null
            ? Cash(ledgers)
            : ledgers.Ledger("ExpenseUnpaidSource", "", fallback.LedgerName, fallback.ParentGroup);
    }
}

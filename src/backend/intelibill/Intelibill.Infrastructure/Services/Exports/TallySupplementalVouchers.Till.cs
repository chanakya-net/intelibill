using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Infrastructure.Services.Exports;

public sealed partial class TallySupplementalVouchers
{
    private async Task<ErrorOr<Success>> ReadTillAsync(SourceWindow window, ReadBudget budget, VoucherCollector vouchers)
    {
        var closes = await budget.LoadAsync(db.TillCloses.Where(close => close.ShopId == window.ShopId
            && close.BusinessDate >= window.From && close.BusinessDate <= window.To && close.Variance != 0m)
            .Select(close => new { close.Id, close.BusinessDate, close.TillName, close.Variance, close.Reason }), row => row.Id);
        var sessions = db.TillSessions.Where(session => session.ShopId == window.ShopId
            && session.BusinessDate >= window.From && session.BusinessDate <= window.To);
        var movements = await budget.LoadAsync(db.TillMovements.Where(movement => movement.ShopId == window.ShopId
            && (movement.SourceType == TillMovementSource.ManualCash || movement.SourceType == TillMovementSource.SaleReturn
                || movement.SourceType == TillMovementSource.SaleReturnVoid)
            && sessions.Any(session => session.Id == movement.SessionId)));
        var sessionIds = movements.Select(movement => movement.SessionId).Distinct().ToArray();
        var tillDetails = await budget.LoadAsync(sessions.Where(session => sessionIds.Contains(session.Id))
            .Select(session => new { session.Id, session.BusinessDate, session.TillName }), row => row.Id);
        var banks = await ReadBanksAsync(window.ShopId, movements.Select(movement => movement.BankAccountId), budget);
        if (budget.Exceeded)
        {
            return budget.LimitError;
        }

        var detailsById = tillDetails.ToDictionary(detail => detail.Id, detail => new TillPostingDay(detail.BusinessDate, detail.TillName));
        foreach (var movement in movements.OrderBy(movement => movement.Id))
        {
            var till = detailsById[movement.SessionId];
            var voucher = movement.SourceType == TillMovementSource.ManualCash
                ? ManualCashVoucher(vouchers.Ledgers, movement, till)
                : RefundVoucher(vouchers.Ledgers, movement, till, banks);
            if (voucher.IsError)
            {
                return voucher.Errors;
            }

            vouchers.Rows.Add(voucher.Value);
        }

        vouchers.Rows.AddRange(closes.Select(close => VarianceVoucher(vouchers.Ledgers,
            new TillVariance(close.Id, close.BusinessDate, close.TillName, close.Variance, close.Reason))));
        return Result.Success;
    }

    private static ErrorOr<AccountingVoucher> ManualCashVoucher(TallyLedgerResolver ledgers, TillMovement movement, TillPostingDay till)
    {
        var mapping = ledgers.Mapping("ManualCashCounter", "");
        var counter = ledgers.Ledger("ManualCashCounter", "", "Cash Transfers (Suspense)", "Suspense A/c");
        var cash = Cash(ledgers);
        var number = Number("TILL", movement.Id);
        if (string.Equals(cash, counter, StringComparison.OrdinalIgnoreCase))
        {
            return Errors.Export.VoucherInvalid(number, "manual cash requires a different counter ledger");
        }

        var cashIn = movement.SignedAmount > 0m;
        var type = IsCashOrBankGroup(mapping?.ParentGroup) ? "Contra" : cashIn ? "Receipt" : "Payment";
        return TwoSides(movement, till, number, type, cashIn ? cash : counter, cashIn ? counter : cash);
    }

    private static bool IsCashOrBankGroup(string? group) =>
        "Cash-in-Hand".Equals(group, StringComparison.OrdinalIgnoreCase)
        || "Bank Accounts".Equals(group, StringComparison.OrdinalIgnoreCase)
        || "Bank OD A/c".Equals(group, StringComparison.OrdinalIgnoreCase);

    private static ErrorOr<AccountingVoucher> RefundVoucher(
        TallyLedgerResolver ledgers,
        TillMovement movement,
        TillPostingDay till,
        IReadOnlyDictionary<Guid, BankLedgerSource> banks)
    {
        var number = Number("REFUND", movement.Id);
        var tender = TenderLedger(ledgers, movement.Method, movement.BankAccountId, banks, "Till refund", number);
        if (tender.IsError)
        {
            return tender.Errors;
        }

        var clearing = RefundClearing(ledgers);
        return movement.SignedAmount > 0m
            ? TwoSides(movement, till, number, "Receipt", tender.Value, clearing)
            : TwoSides(movement, till, number, "Payment", clearing, tender.Value);
    }

    private static AccountingVoucher TwoSides(
        TillMovement movement,
        TillPostingDay till,
        string number,
        string type,
        string debit,
        string credit)
    {
        var amount = Math.Abs(movement.SignedAmount);
        var narration = movement.Reason is null ? till.Name : $"{movement.Reason} — {till.Name}";
        return Voucher((movement.Id.ToString("D"), number, type, till.BusinessDate),
            [new(debit, amount, true), new(credit, amount, false)], narration);
    }

    private static AccountingVoucher VarianceVoucher(TallyLedgerResolver ledgers, TillVariance close)
    {
        var cash = Cash(ledgers);
        var shortExcess = ledgers.Ledger("CashShortExcess", "", "Cash Short/Excess", "Indirect Expenses");
        var amount = Math.Abs(close.Amount);
        var cashDebit = close.Amount > 0m;
        var narration = close.Reason is null ? close.Name : $"{close.Reason} — {close.Name}";
        return Voucher((close.Id.ToString("D"), Number("TILL-CLOSE", close.Id), "Journal", close.BusinessDate),
            [new(cash, amount, cashDebit), new(shortExcess, amount, !cashDebit)], narration);
    }

    private sealed record TillPostingDay(DateOnly BusinessDate, string Name);
    private sealed record TillVariance(Guid Id, DateOnly BusinessDate, string Name, decimal Amount, string? Reason);
}

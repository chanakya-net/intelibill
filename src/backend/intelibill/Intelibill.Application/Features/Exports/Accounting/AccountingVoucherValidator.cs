using ErrorOr;
using Intelibill.Application.Common.Errors;

namespace Intelibill.Application.Features.Exports.Accounting;

public sealed class AccountingVoucherValidator : IAccountingVoucherValidator
{
#pragma warning disable CA1062 // An explicit null guard on voucher would change exception behavior.
    public ErrorOr<Success> Validate(AccountingVoucher voucher)
    {
        if (string.IsNullOrWhiteSpace(voucher.RemoteId))
        {
            return Errors.Export.VoucherInvalid(voucher.Number, "it has no remote id");
        }

        if (voucher.Inventory.Count > 0 && ValidateInventory(voucher) is { } inventoryError)
        {
            return inventoryError;
        }

        if (voucher.Type == "Stock Journal" && voucher.Inventory.Count > 0 && voucher.Lines.Count == 0 && voucher.PartyLedger is null)
        {
            return Result.Success;
        }

        if (voucher.Lines.Count < 2)
        {
            return Errors.Export.VoucherInvalid(voucher.Number, "it needs at least one debit and one credit line");
        }

        if (voucher.PartyLedger is not null
            && !voucher.Lines.Any(line => string.Equals(line.Ledger, voucher.PartyLedger, StringComparison.Ordinal)))
        {
            return Errors.Export.VoucherInvalid(voucher.Number, $"the party ledger {voucher.PartyLedger} is not on any line");
        }

        foreach (var line in voucher.Lines)
        {
            if (ValidateLine(voucher.Number, line) is { } error)
            {
                return error;
            }
        }

        return voucher.Debits == voucher.Credits
            ? Result.Success
            : Errors.Export.VoucherUnbalanced(voucher.Number, voucher.Debits, voucher.Credits);
    }
#pragma warning restore CA1062

    private static Error? ValidateLine(string number, AccountingVoucherLine line)
    {
        if (string.IsNullOrWhiteSpace(line.Ledger))
        {
            return Errors.Export.VoucherInvalid(number, "a line names no ledger");
        }

        if (line.Amount <= 0m || decimal.Round(line.Amount, 2) != line.Amount)
        {
            return Errors.Export.VoucherInvalid(number, $"the {line.Ledger} line amount {line.Amount} is not a positive amount in paise");
        }

        if (line.Bill is not null && line.Bills.Count != 0)
        {
            return Errors.Export.VoucherInvalid(number, $"the {line.Ledger} line has conflicting bill allocations");
        }

        IReadOnlyList<AccountingBillAllocation> bills = line.Bill is { } bill ? [bill] : line.Bills;
        if (bills.Any(allocation => string.IsNullOrWhiteSpace(allocation.Name)))
        {
            return Errors.Export.VoucherInvalid(number, $"the {line.Ledger} bill allocation has no reference name");
        }

        if (bills.Count > 0 && (bills.Any(allocation => !ValidBillAmount(allocation, bills.Count))
            || bills.Sum(allocation => allocation.Amount ?? line.Amount) != line.Amount))
        {
            return Errors.Export.VoucherInvalid(number, $"the {line.Ledger} bill allocations do not equal the ledger amount");
        }

        return null;
    }

    private static bool ValidBillAmount(AccountingBillAllocation allocation, int count) =>
        Enum.IsDefined(allocation.Kind) && (allocation.Amount is { } amount
            ? amount > 0m && decimal.Round(amount, 2) == amount
            : count == 1);

    private static Error? ValidateInventory(AccountingVoucher voucher)
    {
        var stockJournal = voucher.Type == "Stock Journal";
        if (voucher.Inventory.Any(line => !ValidInventoryLine(line, stockJournal)))
        {
            return Errors.Export.VoucherInvalid(voucher.Number, "it has invalid inventory quantity, value or allocation evidence");
        }

        var ledgerTotals = voucher.Lines.GroupBy(line => (line.Ledger, line.IsDebit))
            .ToDictionary(group => group.Key, group => group.Sum(line => line.Amount));
        var inventoryTotals = voucher.Inventory.Where(line => line.Ledger is not null)
            .GroupBy(line => (line.Ledger ?? "", line.IsDebit));

        return inventoryTotals.Any(group => group.Sum(line => line.Amount) > ledgerTotals.GetValueOrDefault(group.Key))
            ? Errors.Export.VoucherInvalid(voucher.Number, "inventory allocations exceed the corresponding ledger amount")
            : null;
    }

    private static bool ValidInventoryLine(AccountingInventoryLine line, bool stockJournal) =>
        !string.IsNullOrWhiteSpace(line.StockItem)
        && !string.IsNullOrWhiteSpace(line.Batch)
        && !string.IsNullOrWhiteSpace(line.Unit)
        && line.QuantityScale is >= 0 and <= 6
        && line.Quantity > 0m
        && decimal.Round(line.Quantity, line.QuantityScale) == line.Quantity
        && line.Rate >= 0m
        && line.Amount >= 0m
        && decimal.Round(line.Amount, 2) == line.Amount
        && (stockJournal ? line.Ledger is null : !string.IsNullOrWhiteSpace(line.Ledger));
}

using ErrorOr;

namespace Intelibill.Domain.Common;

public static partial class Errors
{
    public static class SupplierLedgerEntry
    {
        public static Error BillRequired =>
            Error.Validation("SupplierLedgerEntry.BillRequired", "A bill entry needs its supplier bill and no batch.");

        public static Error CreditSignInvalid =>
            Error.Validation("SupplierLedgerEntry.CreditSignInvalid", "Supplier return credit must be negative.");

        public static Error AmountZero =>
            Error.Validation("SupplierLedgerEntry.AmountZero", "Amount cannot be zero.");

        public static Error BatchRequired =>
            Error.Validation("SupplierLedgerEntry.BatchRequired", "Batch is required for goods received and cost adjustment entries.");

        public static Error BatchNotAllowed =>
            Error.Validation("SupplierLedgerEntry.BatchNotAllowed", "Batch can only be set for receipt-linked entries.");
    }
}

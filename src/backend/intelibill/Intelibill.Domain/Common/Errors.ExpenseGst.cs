using ErrorOr;

namespace Intelibill.Domain.Common;

public static partial class Errors
{
    public static class Expense
    {
        public static Error GstAmountMismatch =>
            Error.Validation("Expense.GstAmountMismatch", "The expense amount must equal its taxable value, tax and cess.");

        public static Error GstAmountOutOfRange =>
            Error.Validation("Expense.GstAmountOutOfRange", "Enter a positive expense amount of at most 99,999,999.99.");

        public static Error GstNotAllowedForTreatment =>
            Error.Validation("Expense.GstNotAllowedForTreatment", "GST details apply only to operating or capital expenses.");

        public static Error GstDetailInvalid =>
            Error.Validation("Expense.GstDetailInvalid", "Check the supplier, bill reference, tax profile and HSN or SAC.");
    }
}

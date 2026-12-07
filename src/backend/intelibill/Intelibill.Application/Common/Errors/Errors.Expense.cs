using ErrorOr;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    public static class Expense
    {
        public static Error InvalidTreatment =>
            Error.Validation("Expense.InvalidTreatment", "Select Unclassified, Operating or CapitalOrOtherExcluded.");

        public static Error GstBillDuplicate =>
            Error.Conflict("Expense.GstBillDuplicate", "This supplier bill number is already recorded for this financial year.");

        public static Error GstOperationKeyRequired =>
            Error.Validation("Expense.GstOperationKeyRequired", "Provide an operation key to record or correct GST expense details.");

        public static Error GstProjectionMissing =>
            Error.Failure("Expense.GstProjectionMissing", "The original GST ledger entry for this expense was not found.");

        public static Error CategoryNameRequired =>
            Error.Validation("Expense.CategoryNameRequired", "Category name is required.");

        public static Error PaidToRequired =>
            Error.Validation("Expense.PaidToRequired", "Paid to is required.");

        public static Error AmountMustBePositive =>
            Error.Validation("Expense.AmountMustBePositive", "Amount must be greater than zero.");

        public static Error NotFound =>
            Error.NotFound("Expense.NotFound", "Expense was not found.");

        public static Error AlreadyVoided =>
            Error.Validation("Expense.AlreadyVoided", "Expense is already voided and cannot be corrected.");

        public static Error CorrectionSourceIneligible(string reason) =>
            ErrorOr.Error.Conflict("Expense.CorrectionSourceIneligible",
                $"While operating access is restricted, a correction may only restate the original expense: {reason}");

        public static Error Forbidden =>
            Error.Forbidden("Expense.Forbidden", "Only owner or manager can record or correct expenses.");

        public static Error SupplierSettlementCorrectionRefused =>
            Error.Validation("Expense.SupplierSettlementCorrectionRefused", "Correct supplier settlement through its payment receipt.");
    }
}

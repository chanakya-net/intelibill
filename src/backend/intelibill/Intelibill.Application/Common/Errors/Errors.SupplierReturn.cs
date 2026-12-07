using ErrorOr;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    public static class SupplierReturn
    {
        public static readonly Error CreditLinesInvalid = Error.Validation(
            "SupplierReturn.CreditLinesInvalid", "Include every shipment line exactly once.");

        public static readonly Error CreditLimitExceeded = Error.Validation(
            "SupplierReturn.CreditLimitExceeded", "Accepted credit must not exceed the receipt's remaining effective cost.");

        public static readonly Error CreditNoteRequired = Error.Validation(
            "SupplierReturn.CreditNoteRequired", "Billed lots need the supplier's credit note number and date.");

        public static readonly Error CreditNoteTotalMismatch = Error.Validation(
            "SupplierReturn.CreditNoteTotalMismatch", "The credit note total must equal the credit accepted.");

        public static readonly Error CreditNoteLinesInvalid = Error.Validation(
            "SupplierReturn.CreditNoteLinesInvalid", "Enter one credit note per original bill with all of its returned lines.");

        public static readonly Error ReturnRequiresBill = Error.Validation(
            "SupplierReturn.ReturnRequiresBill", "Record the supplier bill for these receipt lots before accepting credit.");

        public static readonly Error DebitNoteNotFound = Error.NotFound(
            "SupplierReturn.DebitNoteNotFound", "Purchase debit note was not found.");

        public static Error NotFound =>
            Error.NotFound("SupplierReturn.NotFound", "Supplier return was not found.");

        public static Error PagingInvalid =>
            Error.Validation("SupplierReturn.PagingInvalid", "Page and status are invalid.");

        public static Error SourceIneligible =>
            Error.Conflict(
                "SupplierReturn.SourceIneligible",
                "Completion requires an eligible receipt or shipment already recorded for this shop.");
    }
}

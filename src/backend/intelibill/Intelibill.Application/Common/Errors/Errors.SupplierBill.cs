using ErrorOr;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    public static class SupplierBill
    {
        public static Error LotOnBill =>
            Error.Conflict("SupplierBill.LotOnBill",
                "This receipt lot is on a supplier bill. Correct it through the bill or a supplier return.");

        public static readonly Error NotFound = Error.NotFound("SupplierBill.NotFound", "Supplier bill was not found.");
        public static readonly Error Forbidden = Error.Forbidden(
            "SupplierBill.Forbidden", "Only an owner or manager can record supplier bills.");
        public static readonly Error VoidForbidden = Error.Forbidden(
            "SupplierBill.VoidForbidden", "Only an owner can void supplier bills.");
        public static readonly Error DuplicateDocument = Error.Conflict(
            "SupplierBill.DuplicateDocument", "This supplier document is already recorded for this financial year.");
        public static readonly Error LotNotFound = Error.NotFound(
            "SupplierBill.LotNotFound", "A receipt lot on this bill was not found.");
        public static readonly Error LotSupplierMismatch = Error.Validation(
            "SupplierBill.LotSupplierMismatch", "Every receipt lot on a bill must come from the bill's supplier.");
        public static readonly Error HasLinkedNotes = Error.Conflict(
            "SupplierBill.HasLinkedNotes", "Void the debit or credit notes recorded against this bill first.");
        public static readonly Error ReturnCreditCannotVoid = Error.Conflict(
            "SupplierBill.ReturnCreditCannotVoid", "This credit note is part of an accepted supplier return.");

        public static readonly Error HasAllocations = Error.Conflict(
            "SupplierBill.HasAllocations", "Reverse the payments allocated to this bill before voiding it.");
        public static readonly Error LotPayableBasisMismatch = Error.Validation(
            "SupplierBill.LotPayableBasisMismatch", "A bill cannot mix lots posted before and after the payable basis switch.");
        public static readonly Error ListInvalid = Error.Validation(
            "SupplierBill.ListInvalid", "Choose a valid bill list filter, page size and cursor.");
    }
}

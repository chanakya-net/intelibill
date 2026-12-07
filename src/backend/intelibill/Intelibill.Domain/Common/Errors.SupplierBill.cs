using ErrorOr;

namespace Intelibill.Domain.Common;

public static partial class Errors
{
    public static class SupplierBill
    {
        public static Error SystemSupplierNotAllowed =>
            Error.Validation("SupplierBill.SystemSupplierNotAllowed", "Choose a real supplier for a supplier bill.");

        public static Error SupplierGstProfileIncomplete =>
            Error.Validation("SupplierBill.SupplierGstProfileIncomplete",
                "Add the supplier's GSTIN and state before recording a GST bill.");

        public static Error ImportNotSupported =>
            Error.Validation("SupplierBill.ImportNotSupported", "Bills from overseas or SEZ suppliers are not supported yet.");

        public static Error DocumentNumberInvalid =>
            Error.Validation("SupplierBill.DocumentNumberInvalid", "Enter the supplier's document number (up to 40 characters).");

        public static Error DocumentDateInvalid =>
            Error.Validation("SupplierBill.DocumentDateInvalid", "The document date cannot be in the future or after the booking date.");

        public static Error LinesInvalid =>
            Error.Validation("SupplierBill.LinesInvalid", "A supplier bill needs 1 to 200 lines.");

        public static Error LineInvalid =>
            Error.Validation("SupplierBill.LineInvalid", "Each line needs a positive quantity, a taxable value and a valid HSN or SAC.");

        public static Error RateInvalid =>
            Error.Validation("SupplierBill.RateInvalid", "Choose a valid GST rate for each line.");

        public static Error TaxOverrideOutOfTolerance =>
            Error.Validation("SupplierBill.TaxOverrideOutOfTolerance", "A line's tax can differ from the computed tax by at most 1.00.");

        public static Error TaxNotAllowedForSupplier =>
            Error.Validation("SupplierBill.TaxNotAllowedForSupplier",
                "This supplier cannot charge GST: enter the line without tax or mark reverse charge.");

        public static Error RoundOffInvalid =>
            Error.Validation("SupplierBill.RoundOffInvalid", "Round-off must be between -1.00 and 1.00.");

        public static Error TotalMismatch =>
            Error.Validation("SupplierBill.TotalMismatch", "The bill total does not equal its lines, tax and round-off.");

        public static Error PlaceOfSupplyInvalid =>
            Error.Validation("SupplierBill.PlaceOfSupplyInvalid", "Choose a valid place of supply.");

        public static Error PlaceOfSupplyMismatch =>
            Error.Validation(
                "SupplierBill.PlaceOfSupplyMismatch",
                "A debit or credit note must use the place of supply of its original bill.");

        public static Error OriginalBillInvalid =>
            Error.Validation("SupplierBill.OriginalBillInvalid", "The original bill must be a recorded invoice from the same supplier.");

        public static Error LotAlreadyBilled =>
            Error.Conflict("SupplierBill.LotAlreadyBilled", "This receipt lot is already on another supplier bill.");

        public static Error AlreadyVoided =>
            Error.Conflict("SupplierBill.AlreadyVoided", "This supplier bill is already voided.");

        public static Error VoidReasonInvalid =>
            Error.Validation("SupplierBill.VoidReasonInvalid", "Give a reason of 3 to 255 characters.");

        public static Error SourceInvalid =>
            Error.Validation("SupplierBill.SourceInvalid", "Choose a compatible bill type, source and receipt lots.");

        public static Error RecipientProfileInvalid =>
            Error.Validation("SupplierBill.RecipientProfileInvalid", "Check the shop's GST registration and state.");

        public static Error MetadataInvalid =>
            Error.Validation("SupplierBill.MetadataInvalid", "Check the booking period, notes and document references.");

        public static Error ExternalSelfInvoiceInvalid =>
            Error.Validation("SupplierBill.ExternalSelfInvoiceInvalid",
                "Enter a valid external self-invoice number or date for reverse charge.");

        public static Error TaxComponentsInvalid =>
            Error.Validation("SupplierBill.TaxComponentsInvalid",
                "Enter the tax components for the bill's supply class and place of supply.");
    }
}

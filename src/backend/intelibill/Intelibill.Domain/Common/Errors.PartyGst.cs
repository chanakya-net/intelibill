using ErrorOr;

namespace Intelibill.Domain.Common;

public static partial class Errors
{
    public static class SupplierGst
    {
        public static Error GstinInvalid =>
            Error.Validation("Supplier.GstinInvalid", "The supplier's GSTIN is not valid: check its characters and check digit.");

        public static Error GstinRequired =>
            Error.Validation("Supplier.GstinRequired", "A GSTIN is required for a regular, composition or SEZ supplier.");

        public static Error GstinNotAllowed =>
            Error.Validation("Supplier.GstinNotAllowed", "An unregistered or overseas supplier cannot have a GSTIN.");

        public static Error StateRequired =>
            Error.Validation("Supplier.StateRequired", "Supplier state is required.");

        public static Error StateCodeInvalid =>
            Error.Validation("Supplier.StateCodeInvalid", "Choose an Indian state or union territory for the supplier.");

        public static Error OverseasStateInvalid =>
            Error.Validation("Supplier.OverseasStateInvalid", "An overseas supplier uses state code 96.");

        public static Error GstinStateMismatch =>
            Error.Validation("Supplier.GstinStateMismatch", "The supplier's GSTIN belongs to a different state than the one chosen.");

        public static Error PanInvalid =>
            Error.Validation("Supplier.PanInvalid", "The PAN must be 5 letters, 4 digits and a letter.");

        public static Error PanGstinMismatch =>
            Error.Validation("Supplier.PanGstinMismatch", "The PAN does not match the PAN inside the supplier's GSTIN.");

        public static Error PanNotAllowed =>
            Error.Validation("Supplier.PanNotAllowed", "An overseas supplier cannot have a PAN.");

        public static Error RegistrationTypeInvalid =>
            Error.Validation("Supplier.RegistrationTypeInvalid", "Choose a valid registration type for the supplier.");

        public static Error LegalNameTooLong =>
            Error.Validation("Supplier.LegalNameTooLong", "The legal name cannot exceed 180 characters.");
    }

    public static class CustomerGst
    {
        public static Error GstinInvalid =>
            Error.Validation("Customer.GstinInvalid", "The customer's GSTIN is not valid: check its characters and check digit.");

        public static Error StateCodeInvalid =>
            Error.Validation("Customer.StateCodeInvalid", "Choose an Indian state or union territory for the customer.");

        public static Error GstinStateMismatch =>
            Error.Validation("Customer.GstinStateMismatch", "The customer's GSTIN belongs to a different state than the one chosen.");

        public static Error RegistrationTypeInvalid =>
            Error.Validation("Customer.RegistrationTypeInvalid", "Choose a valid registration type for the customer.");

        public static Error RegistrationTypeNeedsGstin =>
            Error.Validation("Customer.RegistrationTypeNeedsGstin", "This registration type needs the customer's GSTIN.");

        public static Error GstinNotAllowed =>
            Error.Validation("Customer.GstinNotAllowed", "An unregistered customer cannot have a GSTIN.");

        public static Error UinInvalid =>
            Error.Validation("Customer.UinInvalid", "Enter a 15-character UIN starting with a valid GST state code.");
    }
}

using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class Catalogue
    {
        public static Error AccessDenied => Error.Forbidden("Catalogue.AccessDenied", "Only a Licensing Manager can draft plans.");

        public static Error DraftInvalid => Error.Validation("Catalogue.DraftInvalid", "The draft could not be read. Check every field.");

        public static Error NameInvalid => Error.Validation("Catalogue.NameInvalid", "Enter a plan name of 1 to 80 characters.");

        public static Error AmountInvalid =>
            Error.Validation("Catalogue.AmountInvalid", "Prices are whole paise from 0 to 1,000,000,000,000.");

        public static Error CapacityInvalid =>
            Error.Validation("Catalogue.CapacityInvalid", "Capacities are whole numbers from 1 to 100,000; unlimited is not allowed.");

        public static Error ExtraShopTermsInvalid =>
            Error.Validation("Catalogue.ExtraShopTermsInvalid", "Extra-shop prices need an extra-shop offer on a multi-shop plan.");

        public static Error PolicyVersionInvalid =>
            Error.Validation("Catalogue.PolicyVersionInvalid", "Policy versions use letters, digits, dot, dash or underscore.");

        public static Error CustomReasonRequired =>
            Error.Validation("Catalogue.CustomReasonRequired", "Negotiated Custom terms need a reason of 1 to 500 characters.");

        public static Error DraftNotFound => Error.NotFound("Catalogue.DraftNotFound", "The draft was not found. Reload the catalogue.");

        public static Error DraftVersionConflict =>
            Error.Conflict("Catalogue.DraftVersionConflict", "The draft changed. Reload before editing.");

        public static Error PlanKindFixed => Error.Conflict("Catalogue.PlanKindFixed", "A plan's kind cannot change.");

        public static Error Busy => Error.Failure("Catalogue.Busy", "The catalogue is busy. Try again.");

        internal static Error Incomplete =>
            Error.Validation("Catalogue.Incomplete", "Complete every commercial fact before preparing publication.");

        internal static Error PublicationNotApproved =>
            Error.Forbidden("Catalogue.PublicationNotApproved", "Publication is unavailable for this source or configuration.");

        internal static Error RecentMfaRequired => Error.Forbidden("Catalogue.RecentMfaRequired", "Sign in again with MFA to continue.");

        internal static Error PublicationConflict =>
            Error.Conflict("Catalogue.PublicationConflict", "The publication request or terms changed. Review the current version.");

        internal static Error PublishedTrialRequired =>
            Error.Validation("Catalogue.PublishedTrialRequired", "Select the current published trial policy for this source.");

        internal static Error OperationNotFound =>
            Error.NotFound("Catalogue.OperationNotFound", "The publication operation was not found.");

        internal static Error RetirementInvalid =>
            Error.Validation("Catalogue.RetirementInvalid", "Confirm retirement and provide a reason of 1 to 500 characters.");

        internal static Error RetirementConflict => Error.Conflict(
            "Catalogue.RetirementConflict",
            "The retirement request or published version changed. Review the current version.");

        internal static Error RetirementNotFound =>
            Error.NotFound("Catalogue.RetirementNotFound", "The retirement operation was not found.");
    }
}

using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class TrialExtension
    {
        public static Error Invalid => Error.Validation(
            "TrialExtension.Invalid",
            "Enter an exact end with an offset, a reason of 1 to 500 characters and a review reference of 1 to 80 characters. Confirm " +
            "the preview to approve.");

        public static Error EndNotLater =>
            Error.Validation("TrialExtension.EndNotLater", "The new end must be after the current end and in the future.");

        public static Error AccessDenied => Error.Forbidden("TrialExtension.AccessDenied", "Only a Licensing Manager can extend a trial.");

        public static Error RecentMfaRequired => Error.Forbidden("TrialExtension.RecentMfaRequired", "Sign in again with MFA to continue.");

        public static Error TrialNotFound =>
            Error.NotFound("TrialExtension.TrialNotFound", "No trial exists for this shop in the account.");

        public static Error OperationNotFound =>
            Error.NotFound("TrialExtension.OperationNotFound", "The extension operation was not found.");

        public static Error NotEligible =>
            Error.Conflict("TrialExtension.NotEligible", "This trial's coverage is ineligible for extension.");

        public static Error VersionConflict =>
            Error.Conflict("TrialExtension.VersionConflict", "The trial or its account changed. Preview again.");

        public static Error PayloadMismatch =>
            Error.Conflict("TrialExtension.PayloadMismatch", "This operation key belongs to a different request.");

        public static Error Busy => Error.Conflict("TrialExtension.Busy", "Another change to this account is in progress. Try again.");

        public static Error Unavailable => Error.Failure("TrialExtension.Unavailable", "Trial extensions are temporarily unavailable.");
    }
}

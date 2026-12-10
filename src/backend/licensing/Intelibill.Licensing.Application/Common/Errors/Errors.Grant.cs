using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class Grant
    {
        public static Error Invalid => Error.Validation(
            "Grant.Invalid",
            "Name 1 to 100 distinct shops, an explicit start before an explicit end, a member allowance of 1 to 100000, a reason of 1 " +
            "to 500 characters and confirm the preview.");

        public static Error AccessDenied =>
            Error.Forbidden("Grant.AccessDenied", "Only a Licensing Manager can grant complimentary access.");

        public static Error RecentMfaRequired => Error.Forbidden("Grant.RecentMfaRequired", "Sign in again with MFA to continue.");

        public static Error ShopNotAffiliated =>
            Error.Validation("Grant.ShopNotAffiliated", "Every named shop must already belong to this billing account.");

        public static Error InvalidPaymentOrder =>
            Error.Validation("Grant.InvalidPaymentOrder", "Choose a fulfilled order in this account covering all named shops.");

        public static Error AlreadyEnded => Error.Validation("Grant.AlreadyEnded", "A new grant must end in the future.");

        public static Error Overlap =>
            Error.Conflict("Grant.Overlap", "A named shop already has complimentary access in part of this window.");

        public static Error VersionConflict =>
            Error.Conflict("Grant.VersionConflict", "The account's grants or named shops changed since the preview. Preview again.");

        public static Error PayloadMismatch =>
            Error.Conflict("Grant.PayloadMismatch", "This operation key already belongs to a different grant request.");

        public static Error OperationNotFound => Error.NotFound("Grant.OperationNotFound", "The grant operation was not found.");

        public static Error Busy => Error.Conflict("Grant.Busy", "Another change to this account is in progress. Try again.");

        public static Error Unavailable => Error.Failure("Grant.Unavailable", "Complimentary grants are temporarily unavailable.");
    }
}

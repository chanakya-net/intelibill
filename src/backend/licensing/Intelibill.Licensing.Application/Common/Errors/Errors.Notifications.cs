using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class Notifications
    {
        public static Error InvalidCursor =>
            Error.Validation("Notifications.InvalidCursor", "The requested notification cursor does not belong to this account.");

        public static Error ContactInvalid =>
            Error.Validation("Notifications.ContactInvalid", "Enter a valid billing contact email address and operation key.");

        public static Error ContactNotFound => Error.NotFound("Notifications.ContactNotFound", "No matching billing contact was found.");

        public static Error ContactConflict =>
            Error.Conflict("Notifications.ContactConflict", "An active billing contact with that destination or identity already exists.");

        public static Error ContactProofInvalid => Error.Forbidden(
            "Notifications.ContactProofInvalid",
            "The billing contact verification proof is invalid, expired, or already used.");

        public static Error ContactOperationMismatch =>
            Error.Conflict("Notifications.ContactOperationMismatch", "This operation key was already used with different contact details.");

        public static Error Unavailable => Error.Failure("Notifications.Unavailable", "Notification data is temporarily unavailable.");
    }
}

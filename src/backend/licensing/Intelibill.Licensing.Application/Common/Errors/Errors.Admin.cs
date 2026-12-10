using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class Admin
    {
        /// <summary>
        /// The request fails the provider console authority check at the boundary, or the audit read names a scope other
        /// than the provider identity audit.
        /// </summary>
        public static Error AccessDenied => Error.Forbidden("Admin.AccessDenied", "Provider access is unavailable.");

        public static Error AuditInvalidFilter => Error.Validation("Admin.AuditInvalidFilter", "Check the audit filters and page cursor.");

        public static Error CapabilityRecentMfaRequired =>
            Error.Forbidden("Admin.RecentMfaRequired", "Sign in again with your authenticator to edit administrator access.");

        public static Error CapabilityAccessDenied => Error.Forbidden("Admin.AccessDenied", "You cannot manage administrator access.");

        public static Error CapabilityUpdateInvalid =>
            Error.Validation("Admin.CapabilityUpdateInvalid", "Select valid grants and a reason, then confirm the change.");

        public static Error CapabilityTargetUnavailable =>
            Error.NotFound("Admin.CapabilityTargetUnavailable", "The active administrator was not found.");

        public static Error CapabilityVersionConflict =>
            Error.Conflict("Admin.CapabilityVersionConflict", "Administrator access changed. Reload before editing.");

        public static Error OwnerRequiresMfa =>
            Error.Conflict("Admin.OwnerRequiresMfa", "A platform owner must be active and enrolled in MFA.");

        public static Error CapabilityLastRecoverableOwner =>
            Error.Conflict("Admin.LastRecoverableOwner", "This change would leave no recoverable platform owner.");

        public static Error CapabilitiesBusy =>
            Error.Failure("Admin.CapabilitiesBusy", "Administrator access is busy. Reload before editing.");

        public static Error SessionReasonRequired => Error.Validation("Admin.SessionReasonRequired", "Select a device revocation reason.");

        public static Error SessionQuery =>
            Error.Validation("Admin.SessionQuery", "Use a valid page size and cursor for your own sessions.");

        public static Error SessionNotFound => Error.NotFound("Admin.SessionNotFound", "The device session was not found.");

        public static Error DeviceSessionRecentMfaRequired =>
            Error.Forbidden("Admin.RecentMfaRequired", "Sign in again with your authenticator to revoke another device.");

        public static Error SessionEnded => Error.Unauthorized("Admin.SessionEnded", "The provider session has ended.");

        public static Error InvalidSignIn => Error.Unauthorized("Admin.InvalidSignIn", "The sign-in details could not be verified.");

        public static Error InvitationAccessDenied => Error.Forbidden("Admin.AccessDenied", "You cannot manage administrator invitations.");

        public static Error InvitationRecentMfaRequired =>
            Error.Forbidden("Admin.RecentMfaRequired", "Verify your authenticator again to manage administrators.");

        public static Error RecoveryRefused => Error.Unauthorized("Admin.RecoveryRefused", "The recovery details could not be verified.");

        public static Error RecoveryRecentMfaRequired =>
            Error.Forbidden("Admin.RecentMfaRequired", "Verify your authenticator again to review a recovery.");

        public static Error RecoveryAccessDenied => Error.Forbidden("Admin.AccessDenied", "You cannot review administrator recovery.");

        public static Error RecoveryReviewInvalid => Error.Validation(
            "Admin.RecoveryReviewInvalid",
            "Select the reason and verification, enter the evidence reference and confirm the review.");

        public static Error RecoveryTargetUnavailable =>
            Error.NotFound("Admin.RecoveryTargetUnavailable", "No active administrator uses that email.");

        public static Error RecoveryLastRecoverableOwner =>
            Error.Conflict("Admin.LastRecoverableOwner", "This reset would leave no platform owner able to recover access.");

        public static Error RecoveryContinuationRequired => Error.Conflict(
            "Admin.RecoveryContinuationRequired",
            "Save an enrollment continuation key before using your final recovery code.");

        public static Error RecoverySelfReview =>
            Error.Conflict("Admin.RecoverySelfReview", "Use your own recovery codes to recover your access.");

        // The HTTP gates answer these before any handler runs; the gate chooses the status of a 413 or 429.
        public static Error RequestTooLarge => Error.Validation("Admin.RequestTooLarge", "The request is too large.");

        public static Error RequestRejected =>
            Error.Forbidden("Admin.RequestRejected", "The request was refused. Reload the page and try again.");

        public static Error SignInUnavailable => Error.Failure("Admin.SignInUnavailable", "Provider sign-in is unavailable.");

        public static Error Throttled => Error.Custom(429, "Admin.Throttled", "Too many attempts. Try again later.");
    }
}

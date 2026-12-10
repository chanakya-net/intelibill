using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class Suspension
    {
        public static readonly Error Invalid =
            Error.Validation("Suspension.Invalid", "Select a scope and mode, and complete the suspension details.");

        public static readonly Error InvalidRelease =
            Error.Validation("Suspension.InvalidRelease", "Enter a reason and confirm the current release preview.");

        public static readonly Error AccessDenied = Error.Forbidden("Suspension.AccessDenied");

        public static readonly Error RecentMfaRequired =
            Error.Forbidden("Suspension.RecentMfaRequired", "Sign in again with MFA before changing a suspension.");

        public static readonly Error NotFound = Error.NotFound("Suspension.NotFound");

        public static readonly Error VersionConflict =
            Error.Conflict("Suspension.VersionConflict", "The selected scope or its impact changed. Preview it again.");

        public static readonly Error AlreadySuspended =
            Error.Conflict("Suspension.AlreadySuspended", "This scope already has a saved suspension.");

        public static readonly Error PayloadMismatch = Error.Conflict("Suspension.PayloadMismatch");
    }
}

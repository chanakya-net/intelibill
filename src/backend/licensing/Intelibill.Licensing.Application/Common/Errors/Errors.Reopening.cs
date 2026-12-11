using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class Reopening
    {
        internal static Error Invalid =>
            Error.Validation("Reopening.Invalid", "Record the review reason and explicit consent from the current shop owner.");

        internal static Error AccessDenied =>
            Error.Forbidden("Reopening.AccessDenied", "Licensing Manager access is required to review reopening.");

        internal static Error RecentMfaRequired =>
            Error.Forbidden("Reopening.RecentMfaRequired", "Verify MFA again before saving the reopening.");

        internal static Error NotFound =>
            Error.NotFound("Reopening.NotFound", "This closure does not apply to the shop in this billing account.");

        internal static Error VersionConflict =>
            Error.Conflict("Reopening.VersionConflict", "Shop coverage or restrictions changed. Review the current details.");

        internal static Error CoverageRequired =>
            Error.Conflict("Reopening.CoverageRequired", "The shop requires active coverage other than a trial.");

        internal static Error AlreadyReopened =>
            Error.Conflict("Reopening.AlreadyReopened", "This closure has already been reviewed and reopened.");

        internal static Error PayloadMismatch =>
            Error.Conflict("Reopening.PayloadMismatch", "This operation key belongs to a different reopening decision.");

        internal static Error ConsentRequired =>
            Error.Conflict("Reopening.ConsentRequired", "Record new owner consent for this closure, with its own review reference.");
    }
}

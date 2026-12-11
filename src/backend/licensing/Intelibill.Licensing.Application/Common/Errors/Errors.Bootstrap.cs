using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class Bootstrap
    {
        public static Error Unavailable => Error.Conflict("Bootstrap.Unavailable", "Initial setup is unavailable.");

        public static Error InvalidSetup => Error.Validation("Bootstrap.InvalidSetup", "Check the setup proof and password requirements.");

        public static Error ResumeRefused => Error.Unauthorized("Bootstrap.ResumeRefused", "Enrollment could not be resumed.");

        public static Error InvalidPreparation =>
            Error.Validation("Bootstrap.InvalidPreparation", "A verified email, attestation reference and valid origin are required.");

        public static Error Consumed => Error.Conflict("Bootstrap.Consumed", "Initial setup is closed.");

        // The HTTP gates answer these before any handler runs; the gate chooses the status of a 413 or 429.
        public static Error RequestTooLarge => Error.Validation("Bootstrap.RequestTooLarge", "The setup request is too large.");

        public static Error RequestRejected => Error.Forbidden("Bootstrap.RequestRejected", "The setup request was refused.");

        public static Error Throttled => Error.Custom(429, "Bootstrap.Throttled", "Too many attempts. Try again later.");

        /// <summary>The provider boundary's answer when the database under an <c>/api/admin</c> route is unavailable.</summary>
        public static Error StorageUnavailable =>
            Error.Failure("Bootstrap.StorageUnavailable", "Provider access storage is unavailable.");
    }
}

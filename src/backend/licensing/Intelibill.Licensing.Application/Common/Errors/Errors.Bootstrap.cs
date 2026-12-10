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
    }
}

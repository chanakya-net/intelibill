using ErrorOr;

namespace Intelibill.Licensing.Application.Bootstrap;

/// <summary>The refusals of first-owner setup consumption and enrollment resumption.</summary>
public static class BootstrapErrors
{
    public static Error Unavailable => Error.Conflict("Bootstrap.Unavailable", "Initial setup is unavailable.");

    public static Error InvalidSetup =>
        Error.Validation("Bootstrap.InvalidSetup", "Check the setup proof and password requirements.");

    public static Error ResumeRefused => Error.Unauthorized("Bootstrap.ResumeRefused", "Enrollment could not be resumed.");
}

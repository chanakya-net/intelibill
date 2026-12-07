using ErrorOr;

namespace Intelibill.Domain.Common;

public static partial class Errors
{
    public static class TallySettings
    {
        public static Error CompanyNameTooLong =>
            Error.Validation(
                "TallySettings.CompanyNameTooLong",
                "The Tally company name can be at most 100 characters.");

        public static Error CompanyNameInvalid =>
            Error.Validation(
                "TallySettings.CompanyNameInvalid",
                "The Tally company name cannot contain control characters.");

        public static Error VersionConflict =>
            Error.Conflict(
                "TallySettings.VersionConflict",
                "Tally settings were changed by someone else. Reload and try again.");
    }
}

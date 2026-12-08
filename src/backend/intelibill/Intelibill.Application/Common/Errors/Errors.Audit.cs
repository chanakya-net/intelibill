using ErrorOr;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    public static class Audit
    {
        public const string RecordingUnavailableCode = "Audit.RecordingUnavailable";

        public static Error RecordingUnavailable =>
            Error.Failure(
                RecordingUnavailableCode,
                "Audit recording is temporarily unavailable. Please try again.");

        public static Error WindowExceeded =>
            Error.Validation(
                "Audit.WindowExceeded",
                "The requested date range is outside the recent audit search window. Use an audit search export job for older records.");

        public static Error SearchRangeTooLarge =>
            Error.Validation(
                "Audit.SearchRangeTooLarge",
                "An audit search export job can cover at most 366 days.");

        public static Error OwnerOnly =>
            Error.Forbidden(
                "Audit.OwnerOnly",
                "Only the shop owner can access or search audit records.");

        public static Error InvalidCursor =>
            Error.Validation(
                "Audit.InvalidCursor",
                "The audit pagination cursor is invalid.");

        public static Error InvalidDateRange =>
            Error.Validation(
                "Audit.InvalidDateRange",
                "Start time must be on or before end time.");

        public static Error ArchiveNotConfigured =>
            Error.Conflict(
                "Audit.ArchiveNotConfigured",
                "Audit archive storage is not enabled in this environment.");
    }
}

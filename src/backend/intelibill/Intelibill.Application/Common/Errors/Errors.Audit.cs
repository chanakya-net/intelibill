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
    }
}

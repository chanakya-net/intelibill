using ErrorOr;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    public static class GstLedger
    {
        public static Error PeriodInvalid => Error.Validation(
            "GstLedger.PeriodInvalid",
            "Choose months as yyyy-MM, from not after to, at most twelve months.");

        public static Error BackfillConflict => Error.Conflict(
            "GstLedger.BackfillConflict",
            "Another rebuild of the GST ledger ran at the same time. Run it again.");
    }
}

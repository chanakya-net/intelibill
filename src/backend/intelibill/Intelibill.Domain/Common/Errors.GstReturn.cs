using ErrorOr;

namespace Intelibill.Domain.Common;

public static partial class Errors
{
    public static class GstReturn
    {
        public static Error AlreadyFiled =>
            Error.Conflict("GstReturn.AlreadyFiled", "This GST return is already filed.");

        public static Error PeriodNotEnded =>
            Error.Conflict(
                "GstReturn.PeriodNotEnded",
                "A GST return can be prepared only after its last day has passed.");

        public static Error NotPrepared =>
            Error.Conflict("GstReturn.NotPrepared", "Prepare the return before marking it filed.");

        public static Error FiguresChanged =>
            Error.Conflict(
                "GstReturn.FiguresChanged",
                "The figures changed since they were prepared. Download and prepare the return again.");

        public static Error ArnInvalid =>
            Error.Validation("GstReturn.ArnInvalid", "Enter the 15-character ARN shown on the GST portal.");

        public static Error FiledOnInvalid =>
            Error.Validation(
                "GstReturn.FiledOnInvalid",
                "The filing date must be after the period ends and not in the future.");
    }
}

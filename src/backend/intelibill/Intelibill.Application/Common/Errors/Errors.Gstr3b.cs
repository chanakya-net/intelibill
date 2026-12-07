using ErrorOr;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    public static class Gstr3b
    {
        public static Error PeriodInvalid =>
            Error.Validation("Gstr3b.PeriodInvalid", "Use yyyy-MM for a month or yyyy-Q1 through yyyy-Q4 for a calendar quarter.");

        public static Error ShopNotRegular =>
            Error.Validation("Gstr3b.ShopNotRegular", "The GSTR-3B worksheet is available only for shops with a regular GST registration.");

        public static Error PeriodNotForFrequency =>
            Error.Validation("Gstr3b.PeriodNotForFrequency", "This period does not match the shop's GST filing frequency.");

        public static Error RcmOffsetSourceUnavailable =>
            Error.Validation("Gstr3b.RcmOffsetSourceUnavailable", "Select an eligible reverse-charge source with the required evidence.");

        public static Error RcmOffsetExceedsEligible =>
            Error.Conflict("Gstr3b.RcmOffsetExceedsEligible", "The offset exceeds the remaining eligible tax for this source.");

        public static Error AdjustmentNotFound =>
            Error.NotFound("Gstr3b.AdjustmentNotFound", "The GSTR-3B adjustment was not found.");

        public static Error AdjustmentAlreadyReversed =>
            Error.Conflict("Gstr3b.AdjustmentAlreadyReversed", "The GSTR-3B adjustment has already been reversed.");

        public static Error ExportViewInvalid =>
            Error.Validation("Gstr3b.ExportViewInvalid", "Choose the current or filed GSTR-3B export view.");

        public static Error ExportFiledUnavailable =>
            Error.NotFound("Gstr3b.ExportFiledUnavailable", "No filed GSTR-3B snapshot is available for this period.");
    }
}

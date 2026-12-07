using System.Globalization;
using ErrorOr;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    public static class GstReturn
    {
        public static Error OwnerRequired =>
            Error.Forbidden("GstReturn.OwnerRequired", "Only an owner can prepare or file a GST return.");

        public static Error OwnerOrManagerRequired =>
            Error.Forbidden("GstReturn.OwnerOrManagerRequired", "Only an owner or manager can view GST returns.");

        public static Error PeriodInvalid =>
            Error.Validation(
                "GstReturn.PeriodInvalid",
                "The period must be the first month of a return period, written yyyy-MM.");

        public static Error ReturnTypeInvalid =>
            Error.Validation("GstReturn.ReturnTypeInvalid", "The return type must be gstr1, iff or gstr3b.");

        public static Error NotApplicable =>
            Error.Validation(
                "GstReturn.NotApplicable",
                "This return does not apply to the shop's filing frequency for that period.");

        public static Error FiguresUnavailable =>
            Error.Conflict("GstReturn.FiguresUnavailable", "Figures for this return are not available yet.");

        public static Error Busy =>
            Error.Conflict("GstReturn.Busy", "The GST return period is busy; try again.");

        public static Error DocumentInFiledReturn =>
            Error.Conflict(
                "GstReturn.DocumentInFiledReturn",
                "This document was reported in a filed GST return and can no longer be cancelled.");

        public static Error PostingMonthFiled(DateOnly monthStart) =>
            Error.Conflict(
                "GstReturn.PostingMonthFiled",
                $"{monthStart.ToString("MMMM yyyy", CultureInfo.InvariantCulture)} is covered by a filed GST return. " +
                "Reopen it only by acknowledging that late documents will be reported in the next open return.");

        public static Error OperationKeyRequired =>
            Error.Validation("GstReturn.OperationKeyRequired", "An operation key is required.");

        public static Error Gstr1BlockingIssues(
            IReadOnlyList<string> codes,
            IReadOnlyDictionary<string, int> counts) =>
            Error.Conflict(
                "GstReturn.Gstr1BlockingIssues",
                "Resolve the blocking items in the GSTR-1 checklist before preparing the return.",
                new Dictionary<string, object>
                {
                    ["codes"] = codes,
                    ["counts"] = counts,
                });

        public static Error PeriodTooLong =>
            Error.Validation("GstReturn.PeriodTooLong", "A GSTR-1 covers at most one quarter.");

        public static Error NotRegularTaxpayer =>
            Error.Conflict(
                "GstReturn.NotRegularTaxpayer",
                "GSTR-1 applies only to a shop registered as a regular taxpayer.");
    }
}

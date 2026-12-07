using ErrorOr;

namespace Intelibill.Domain.Common;

public static partial class Errors
{
    public static class Gstr2bCase
    {
        public static Error CaseAlreadyResolved =>
            Error.Conflict("Gstr2b.CaseAlreadyResolved", "The GSTR-2B case is already resolved.");
        public static Error ActionNotAllowed =>
            Error.Validation("Gstr2b.ActionNotAllowed", "This action is not available for the case.");
        public static Error ReasonRequired =>
            Error.Validation("Gstr2b.ReasonRequired", "Give a reason for this action.");
        public static Error IneligibilityReasonRequired =>
            Error.Validation("Gstr2b.IneligibilityReasonRequired", "Choose why the credit is not eligible.");
    }
}

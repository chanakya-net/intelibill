using ErrorOr;

namespace Intelibill.Domain.Common;

public static partial class Errors
{
    public static class Gstr3bAdjustment
    {
        public static Error RowNotAdjustable =>
            Error.Validation("Gstr3b.AdjustmentRowNotAdjustable", "This GSTR-3B row cannot be adjusted manually.");
        public static Error BasisNotAllowed =>
            Error.Validation("Gstr3b.AdjustmentBasisNotAllowed", "This reason type cannot be used for the selected row.");
        public static Error AmountInvalid =>
            Error.Validation("Gstr3b.AdjustmentAmountInvalid",
                "Enter non-negative tax amounts with up to two decimals and at least one positive amount.");
        public static Error ReasonRequired =>
            Error.Validation("Gstr3b.AdjustmentReasonRequired", "Give a reason of up to 500 characters for the adjustment.");
        public static Error RcmOffsetEvidenceRequired =>
            Error.Validation("Gstr3b.RcmOffsetEvidenceRequired", "Choose the RCM document and enter the GST offset reference.");
        public static Error IsReversal =>
            Error.Conflict("Gstr3b.AdjustmentIsReversal", "A reversal cannot itself be reversed.");
    }
}

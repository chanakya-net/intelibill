using ErrorOr;

namespace Intelibill.Domain.Common;

public static partial class Errors
{
    public static class Payment
    {
        public static Error AllocationTargetTypeInvalid =>
            Error.Validation("Payment.AllocationTargetTypeInvalid", "This payment cannot settle that kind of document.");

        public static Error AllocationAmountInvalid =>
            Error.Validation("Payment.AllocationAmountInvalid", "Allocation amount must be greater than zero with at most two decimals.");

        public static Error AllocationTargetRequired =>
            Error.Validation("Payment.AllocationTargetRequired", "Allocation target is required.");
    }
}

using ErrorOr;

namespace Intelibill.Domain.Common;

public static partial class Errors
{
    public static class PurchaseReceiptReversal
    {
        public static Error Invalid => Error.Validation(
            "PurchaseReceipt.ReversalInvalid",
            "Reversal requires a reason and exact positive receipt quantity and nonnegative cost.");
    }
}

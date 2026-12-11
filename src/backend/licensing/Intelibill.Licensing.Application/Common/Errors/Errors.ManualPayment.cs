using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class ManualPayment
    {
        public static Error Invalid => Error.Validation("ManualPayment.Invalid", "Enter one complete verified receipt for this order.");

        public static Error Unavailable => Error.Failure("ManualPayment.Unavailable", "Manual payment confirmation is unavailable.");

        public static Error AccessDenied => Error.Forbidden("ManualPayment.AccessDenied", "Billing capability is required.");

        public static Error RecentMfaRequired => Error.Forbidden("ManualPayment.RecentMfaRequired", "Verify your MFA again to continue.");

        public static Error OrderNotFound => Error.NotFound("ManualPayment.OrderNotFound", "This accepted order is unavailable.");

        public static Error OperationNotFound => Error.NotFound("ManualPayment.OperationNotFound", "This confirmation is unavailable.");

        public static Error PayloadMismatch => Error.Conflict("ManualPayment.PayloadMismatch", "This confirmation key was already used.");

        public static Error ReferenceConflict =>
            Error.Conflict("ManualPayment.ReferenceConflict", "This payment reference was already recorded.");
    }
}

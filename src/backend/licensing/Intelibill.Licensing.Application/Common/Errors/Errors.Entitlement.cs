using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class Entitlement
    {
        // The merchant's signed events are answered with a bare status, so these codes have no description of their own.
        public static Error InvalidMerchantEvent => Error.Validation("Entitlement.InvalidMerchantEvent");

        public static Error Replayed => Error.Unauthorized("Entitlement.Replayed");

        public static Error EventMismatch => Error.Conflict("Entitlement.EventMismatch");
    }
}

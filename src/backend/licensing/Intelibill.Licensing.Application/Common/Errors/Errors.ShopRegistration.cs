using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class ShopRegistration
    {
        public static readonly Error AccessDenied =
            Error.Forbidden("ShopRegistration.AccessDenied", "Registration read permission is required.");

        public static readonly Error InvalidLookup =
            Error.Validation("ShopRegistration.InvalidLookup", "Refresh the registered shop search.");

        /// <summary>The delivered registration conflicts with the one already recorded. The receiver answers a bare 409.</summary>
        public static readonly Error Conflict =
            Error.Conflict("ShopRegistration.Conflict", "The shop registration conflicts with the one already recorded.");
    }
}

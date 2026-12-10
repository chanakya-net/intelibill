using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class PaymentProvider
    {
        public static readonly Error Denied = Error.Forbidden("PaymentProvider.Denied", "Provider routing capability is required.");

        public static readonly Error RecentMfaRequired =
            Error.Forbidden("PaymentProvider.RecentMfaRequired", "Verify MFA again before selecting a provider.");

        public static readonly Error Invalid =
            Error.Validation("PaymentProvider.Invalid", "A configured profile, operation key, revision and reason are required.");

        public static readonly Error Changed =
            Error.Conflict("PaymentProvider.Changed", "Provider selection changed. Reload its revision.");

        public static readonly Error ConfigurationUnavailable =
            Error.Conflict("PaymentProvider.ConfigurationUnavailable", "The exact provider configuration is unavailable.");

        public static readonly Error OperationMissing =
            Error.NotFound("PaymentProvider.OperationMissing", "No selection was recorded for this operation.");
    }
}

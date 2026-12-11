using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class Mfa
    {
        public static readonly Error Unavailable =
            Error.Unauthorized("Mfa.Unavailable", "Authenticator enrollment or verification is unavailable.");

        public static readonly Error KeyUnavailable =
            Error.Failure("Mfa.KeyUnavailable", "Authenticator verification is temporarily unavailable.");

        public static Error Throttled(DateTimeOffset retryAt) => Error.Custom(429, "Mfa.Throttled",
            "Too many attempts. Try again later.", new Dictionary<string, object> { ["retryAt"] = retryAt });

        public static Error InvalidProof => Error.Validation("Mfa.InvalidProof", "Enter a current authenticator code.");

        public static Error InvalidRecoveryCode => Error.Validation("Mfa.InvalidRecoveryCode", "The recovery code could not be verified.");

        // The HTTP gates answer these before any handler runs; the gate chooses the status of a 413 or 429.
        public static Error RequestTooLarge => Error.Validation("Mfa.RequestTooLarge", "The verification request is too large.");

        public static Error RequestRejected => Error.Forbidden("Mfa.RequestRejected", "The verification request was refused.");
    }
}

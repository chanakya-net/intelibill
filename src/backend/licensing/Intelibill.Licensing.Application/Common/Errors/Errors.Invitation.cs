using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class Invitation
    {
        public static Error InvalidEmail => Error.Validation("Invitation.InvalidEmail", "Enter the administrator's email address.");

        public static Error AlreadyAdmin => Error.Conflict("Invitation.AlreadyAdmin", "This email already belongs to an administrator.");

        public static Error DeliveryUnavailable =>
            Error.Failure("Invitation.DeliveryUnavailable", "The invitation email could not be sent. Try again later.");

        public static Error Invalid =>
            Error.Validation("Invitation.Invalid", "Check the invitation link, your email and the password requirements.");

        public static Error Unavailable =>
            Error.Conflict("Invitation.Unavailable", "This invitation has expired or has already been used.");
    }
}

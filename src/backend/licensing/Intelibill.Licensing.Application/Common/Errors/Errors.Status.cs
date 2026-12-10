using ErrorOr;

namespace Intelibill.Licensing.Application.Common.Errors;

public static partial class Errors
{
    public static class Status
    {
        public static Error ShopNotFound => Error.NotFound("Status.ShopNotFound", "No status exists for that shop in this account.");

        public static Error AccessDenied =>
            Error.Forbidden("Status.AccessDenied", "Only Support, Billing or Licensing Manager administrators can read access status.");

        public static Error Unavailable => Error.Failure("Status.Unavailable", "Access status is temporarily unavailable.");

        public static Error DevicePermitAccessDenied => Error.Forbidden(
            "Status.AccessDenied",
            "Only Support, Licensing Manager or Security administrators can read device permission.");
    }
}

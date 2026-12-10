using ErrorOr;

namespace Intelibill.Licensing.Application.Registrations;

/// <summary>Errors of the registered shop directory.</summary>
public static class ShopRegistrationErrors
{
    public static readonly Error AccessDenied =
        Error.Forbidden("ShopRegistration.AccessDenied", "Registration read permission is required.");

    public static readonly Error InvalidLookup =
        Error.Validation("ShopRegistration.InvalidLookup", "Refresh the registered shop search.");
}

using ErrorOr;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>The refusals of the device-session routes and of the session store behind them.</summary>
public static class AdminDeviceSessionErrors
{
    public static Error ReasonRequired => Error.Validation("Admin.SessionReasonRequired", "Select a device revocation reason.");
    public static Error InvalidQuery => Error.Validation("Admin.SessionQuery", "Use a valid page size and cursor for your own sessions.");
    public static Error TargetUnavailable => Error.NotFound("Admin.SessionNotFound", "The device session was not found.");
    public static Error RecentMfaRequired =>
        Error.Forbidden("Admin.RecentMfaRequired", "Sign in again with your authenticator to revoke another device.");
}

using ErrorOr;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.AdminIdentities;

public interface IAdminSessionStore
{
    Task<ErrorOr<AdminSessionGrant>> OpenAsync(string? normalizedEmail, Func<string?, bool> passwordMatches,
        string? otp, CancellationToken cancellationToken);

    Task<AdminSessionAccess?> AuthorizeAsync(Guid adminId, Guid sessionId, DateTimeOffset accessExpiresAt,
        CancellationToken cancellationToken);

    Task<ErrorOr<AdminDeviceSessionPage>> ListDevicesAsync(AdminSessionCaller caller, int pageSize,
        AdminDeviceSessionSeek? seek, CancellationToken token);

    Task<ErrorOr<Success>> RevokeDeviceAsync(AdminSessionCaller caller, Guid targetId, AuditReason reason,
        CancellationToken token);

    Task SignOutDeviceAsync(AdminSessionCaller caller, CancellationToken token);
}

public sealed record AdminSessionAccess(Guid AdminId, DateTimeOffset MfaVerifiedAt, IReadOnlyList<string> Capabilities);

public interface IAdminSignInBudget
{
    Task<DateTimeOffset?> TakeAsync(string accountSubject, DateTimeOffset now, CancellationToken cancellationToken);
}

public static class AdminSignInErrors
{
    public static Error Refused => Error.Unauthorized("Admin.InvalidSignIn", "The sign-in details could not be verified.");
}

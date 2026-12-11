using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>
/// Live authority for reviewed reopening, re-read under lock: an active, MFA-enrolled Licensing Manager on a live
/// session, with recent MFA where the step asks for it. Answers the session's MFA time.
/// </summary>
internal static class ReopeningAuthority
{
    internal static async Task<ErrorOr<DateTimeOffset>> LockProviderAndAuthorizeAsync(
        ISubscriptionStatusStore scope,
        TimeProvider sessionClock,
        AdminSessionCaller caller,
        bool recentMfa,
        CancellationToken ct)
    {
        var (actor, session) = await scope.LockProviderAsync(caller, ct);
        var now = sessionClock.GetUtcNow();
        if (session is null || now >= caller.AccessExpiresAt || !session.IsLiveAt(now) ||
            actor is not { DeactivatedAt: null, MfaEnrolledAt: not null })
        {
            return Errors.Admin.SessionEnded;
        }

        if (!actor.Capabilities.HasFlag(AdminCapability.LicensingManager))
        {
            return Errors.Reopening.AccessDenied;
        }

        if (recentMfa && !new ProviderActor(caller.AdminId, session.MfaVerifiedAt).HasRecentMfa(now))
        {
            return Errors.Reopening.RecentMfaRequired;
        }

        return session.MfaVerifiedAt;
    }
}

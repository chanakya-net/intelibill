using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Trials;

/// <summary>
/// Live authority for trial extensions, re-read under lock: an active, MFA-enrolled administrator holding the persisted
/// Licensing Manager grant on a live session, with recent MFA where the step asks for it.
/// </summary>
internal static class TrialExtensionAuthority
{
    internal static async Task<Error?> LockProviderAndAuthorizeAsync(
        ITrialExtensionStore store,
        TimeProvider sessionClock,
        AdminSessionCaller caller,
        bool recentMfa,
        CancellationToken ct)
    {
        var (actor, session) = await store.LockProviderAsync(caller, ct);
        var now = sessionClock.GetUtcNow();
        if (session is null || now >= caller.AccessExpiresAt || !session.IsLiveAt(now)
            || actor is not { DeactivatedAt: null, MfaEnrolledAt: not null })
        {
            return Errors.Admin.SessionEnded;
        }

        if (!actor.Capabilities.HasFlag(AdminCapability.LicensingManager))
        {
            return Errors.TrialExtension.AccessDenied;
        }

        if (recentMfa && !new ProviderActor(caller.AdminId, session.MfaVerifiedAt).HasRecentMfa(now))
        {
            return Errors.TrialExtension.RecentMfaRequired;
        }

        return null;
    }
}

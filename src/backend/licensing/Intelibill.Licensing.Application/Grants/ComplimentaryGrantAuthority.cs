using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Grants;

/// <summary>
/// Live authority for complimentary grants, re-read under lock: an active, MFA-enrolled administrator holding the
/// persisted Licensing Manager grant on a live session, with recent MFA where the step asks for it.
/// </summary>
internal static class ComplimentaryGrantAuthority
{
    internal static async Task<Error?> AuthorizeAsync(IComplimentaryGrantStore store, TimeProvider sessionClock,
        AdminSessionCaller caller, bool recentMfa, CancellationToken ct)
    {
        var (actor, session) = await store.LockProviderAsync(caller, ct);
        var now = sessionClock.GetUtcNow();
        if (session is null || now >= caller.AccessExpiresAt || !session.IsLiveAt(now)
            || actor is not { DeactivatedAt: null, MfaEnrolledAt: not null })
            return AdminRefreshErrors.SessionEnded;
        if (!actor.Capabilities.HasFlag(AdminCapability.LicensingManager)) return ComplimentaryGrantErrors.AccessDenied;
        if (recentMfa && !new ProviderActor(caller.AdminId, session.MfaVerifiedAt).HasRecentMfa(now))
            return ComplimentaryGrantErrors.RecentMfa;
        return null;
    }
}

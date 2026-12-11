using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>
/// Live Licensing Manager authority for provider coverage exception and transfer decisions, re-read under lock: an
/// active, MFA-enrolled administrator on a live session, with recent MFA where the step asks for it. Answers the
/// session's MFA time and the instant authority was judged at.
/// </summary>
internal static class CoverageAdminAuthority
{
    internal static async Task<(Error? Error, DateTimeOffset? MfaVerifiedAt, DateTimeOffset? AuthorizedAt)> LockProviderAndAuthorizeAsync(

        ICoverageReplacementExceptionStore store,
        TimeProvider sessionClock,
        AdminSessionCaller caller,
        bool recentMfa,
        CancellationToken ct)
    {
        var (actor, session) = await store.LockProviderAsync(caller, ct);
        var now = SubscriptionStatusProjection.EvaluationInstant(sessionClock);
        if (session is null || now >= caller.AccessExpiresAt || !session.IsLiveAt(now)
            || actor is not { DeactivatedAt: null, MfaEnrolledAt: not null })
        {
            return (Errors.Admin.SessionEnded, null, null);
        }

        if (!actor.Capabilities.HasFlag(AdminCapability.LicensingManager))
        {
            return (Errors.Coverage.ExceptionAccessDenied, null, null);
        }

        if (recentMfa && !new ProviderActor(caller.AdminId, session.MfaVerifiedAt).HasRecentMfa(now))
        {
            return (Errors.Coverage.ExceptionRecentMfaRequired, null, null);
        }

        return (null, session.MfaVerifiedAt, now);
    }
}

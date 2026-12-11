using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Status;

/// <summary>
/// Live authority for every provider status read. A live, MFA-enrolled administrator on a live session needs the
/// persisted Support, Billing or Licensing Manager grant (re-read under lock); commercial facts need Billing or
/// Licensing Manager. Platform Owner and Security Administrator alone grant nothing here.
/// </summary>
internal static class ProviderStatusAuthority
{
    private const AdminCapability Readers = AdminCapability.Support | AdminCapability.Billing | AdminCapability.LicensingManager;
    private const AdminCapability Commercial = AdminCapability.Billing | AdminCapability.LicensingManager;

    /// <summary>Live authority under the identity → session lock order; the value says whether commercial facts are allowed.</summary>
    internal static async Task<ErrorOr<bool>> LockAndAuthorizeAsync(ISubscriptionStatusStore store, TimeProvider sessionClock,
        AdminSessionCaller caller, CancellationToken ct)
    {
        var (actor, session) = await store.LockProviderForReadAsync(caller, ct);
        var now = sessionClock.GetUtcNow();
        if (session is null || now >= caller.AccessExpiresAt || !session.IsLiveAt(now)
            || actor is not { DeactivatedAt: null, MfaEnrolledAt: not null })
        {
            return Errors.Admin.SessionEnded;
        }

        if ((actor.Capabilities & Readers) == 0)
        {
            return Errors.Status.AccessDenied;
        }

        return (actor.Capabilities & Commercial) != 0;
    }
}

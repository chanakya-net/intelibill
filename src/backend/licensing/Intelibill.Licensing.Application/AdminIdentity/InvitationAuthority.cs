using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>The authority check that both the invitation page and the invite itself run first.</summary>
internal static class InvitationAuthority
{
    /// <summary>
    /// Confirms the actor's recent MFA and persisted platform-owner authority, and returns the
    /// provider origin that invitation links and request checks are bound to.
    /// </summary>
    internal static async Task<ErrorOr<string>> AuthorizeAsync(IAdminInvitationStore store, TimeProvider clock,
        ProviderActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!actor.HasRecentMfa(clock.GetUtcNow()))
        {
            return Errors.Admin.InvitationRecentMfaRequired;
        }

        var origin = await store.FindOwnerOriginAsync(actor.AdminId, cancellationToken);
        return origin is null
            ? Errors.Admin.InvitationAccessDenied
            : origin;
    }
}

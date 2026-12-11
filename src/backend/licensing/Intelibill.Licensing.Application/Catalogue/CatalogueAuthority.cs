using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Domain.Policies;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>
/// Live authority for catalogue drafts: an active, MFA-enrolled administrator holding the persisted Licensing
/// Manager grant, on a live session. Platform Owner alone does not qualify.
/// </summary>
internal static class CatalogueAuthority
{
    internal static async Task<Error?> EnterAsync(ICatalogueDraftStore store, AdminSessionCaller caller,
        TimeProvider clock, CancellationToken token, bool recentMfa = false)
    {
        var (actor, session) = await store.LockAuthorityAsync(caller, token);
        var now = clock.GetUtcNow();
        if (session is null || now >= caller.AccessExpiresAt || !session.IsLiveAt(now)
            || actor is not { DeactivatedAt: null, MfaEnrolledAt: not null })
        {
            return Errors.Admin.SessionEnded;
        }

        if (!actor.Capabilities.HasFlag(AdminCapability.LicensingManager))
        {
            return Errors.Catalogue.AccessDenied;
        }

        if (recentMfa && !new ProviderActor(caller.AdminId, session.MfaVerifiedAt).HasRecentMfa(now))
        {
            return Errors.Catalogue.RecentMfaRequired;
        }

        await store.EnterCatalogueAsync(actor.Id, token);
        return null;
    }

    internal static bool ValidSource(int expected, Guid? source, int? sourceRevision) =>
        source is null && sourceRevision is null
        || expected == 0 && source is { } id && id != Guid.Empty && sourceRevision is > 0;

    /// <summary>A create names no draft; an ordinary save may name only a real draft version (checked under lock).</summary>
    internal static bool ValidTarget(int expected, Guid? draftVersionId) =>
        draftVersionId is null || expected > 0 && draftVersionId != Guid.Empty;

    /// <summary>
    /// A successor restarts its revision at 1, so the revision alone cannot tell a stale predecessor editor from the
    /// current one: an ordinary save must name the exact open draft version as well.
    /// </summary>
    internal static bool Targets(Guid draftId, int revision, Guid? expectedDraftVersionId, int expected) =>
        expectedDraftVersionId == draftId && revision == expected;

    internal static Error? ToError(CatalogueRuleViolation violation) => violation switch
    {
        CatalogueRuleViolation.None => null,
        CatalogueRuleViolation.NameInvalid => Errors.Catalogue.NameInvalid,
        CatalogueRuleViolation.AmountInvalid => Errors.Catalogue.AmountInvalid,
        CatalogueRuleViolation.CapacityInvalid => Errors.Catalogue.CapacityInvalid,
        CatalogueRuleViolation.ExtraShopTermsInvalid => Errors.Catalogue.ExtraShopTermsInvalid,
        CatalogueRuleViolation.PolicyVersionInvalid => Errors.Catalogue.PolicyVersionInvalid,
        CatalogueRuleViolation.CustomReasonRequired => Errors.Catalogue.CustomReasonRequired,
        _ => Errors.Catalogue.DraftInvalid,
    };
}

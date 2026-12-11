using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Security;

namespace Intelibill.Application.Features.Shops.GstLookup;

public sealed class GstLookupPreparation(IExternalShopGstLookup provider, IShopGstLookupDrafts drafts, TimeProvider timeProvider)
{
#pragma warning disable CA1062 // An explicit null guard on session would change exception behavior.
    public async Task<ErrorOr<ShopGstLookupResult>> LookupAsync(
        string gstin, SessionClaims session, PartyGstLookupScope? partyScope, CancellationToken ct)
    {
        var lookup = await provider.LookupAsync(gstin, ct);
        if (lookup.IsError)
        {
            return lookup.Errors;
        }

        if (lookup.Value is ExternalShopGstLookup.Pending pending)
        {
            return new ShopGstLookupPending(pending.RetryAfterSeconds);
        }

        if (lookup.Value is not ExternalShopGstLookup.Found found)
        {
            return Errors.Shop.GstLookupUnavailable;
        }

        var lookupId = Guid.NewGuid();
        var draft = new ShopGstLookupDraft(
            session.UserId, session.SessionId, gstin, found.Provider, timeProvider.GetUtcNow(), found.ResponseJson)
        {
            PartyScope = partyScope,
            SourceShopId = partyScope is null ? session.ActiveShopId : null,
            LegalName = found.Preview.LegalName,
        };

        if (!drafts.TryStore(lookupId, draft))
        {
            return Errors.Shop.GstLookupUnavailable;
        }

        return found.Preview with { LookupId = lookupId };
    }
#pragma warning restore CA1062
}

using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Shops.GstLookup;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Parties;

public sealed class PartyCreation(
    IShopGstLookupDrafts drafts,
    IPartyGstLookupSnapshotRepository snapshots)
{
    public void ClearDraft(Guid? lookupId)
    {
        if (lookupId is { } id)
        {
            drafts.Remove(id);
        }
    }

#pragma warning disable CA1062 // An explicit null guard on customer and session would change exception behavior.
    public ErrorOr<ShopGstLookupDraft?> StageLookup(Customer customer, SessionClaims session, Guid? lookupId) =>
        StageLookup(session, lookupId, customer.Id, customer.Gstin, GstLookupPartyType.Customer);
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on session and supplier would change exception behavior.
    public ErrorOr<ShopGstLookupDraft?> StageLookup(Supplier supplier, SessionClaims session, Guid? lookupId) =>
        StageLookup(session, lookupId, supplier.Id, supplier.Gstin, GstLookupPartyType.Supplier);
#pragma warning restore CA1062

    private ErrorOr<ShopGstLookupDraft?> StageLookup(
        SessionClaims session, Guid? lookupId, Guid partyId, string? gstin, GstLookupPartyType partyType)
    {
        if (lookupId is not { } id)
        {
            return (ShopGstLookupDraft?)null;
        }

        var lookup = drafts.Find(id, session.UserId, session.SessionId);
        if (lookup?.PartyScope is not { } scope || scope.ShopId != session.ActiveShopId ||
            scope.PartyType != partyType || lookup.Gstin != gstin)
        {
            return Errors.Shop.GstLookupExpired;
        }

        var snapshot = partyType == GstLookupPartyType.Customer
            ? PartyGstLookupSnapshot.ForCustomer(
                id,
                scope.ShopId,
                partyId,
                lookup.Gstin,
                (lookup.Provider, lookup.RetrievedAt, lookup.ResponseJson))
            : PartyGstLookupSnapshot.ForSupplier(
                id,
                scope.ShopId,
                partyId,
                lookup.Gstin,
                (lookup.Provider, lookup.RetrievedAt, lookup.ResponseJson));
        snapshots.Add(snapshot);
        return lookup;
    }
}

using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Shops.GstLookup;
using PartyGstLookupConstraints = Intelibill.Domain.Common.PartyGstLookupConstraints;
using SupplierConstraints = Intelibill.Domain.Common.SupplierConstraints;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Parties;

public sealed class PartyCreation(
    DefinitionCreationTransaction transaction,
    IUnitOfWork unitOfWork,
    IShopGstLookupDrafts drafts,
    IPartyGstLookupSnapshotRepository snapshots)
{
    public async Task<ErrorOr<T>> RunAsync<T>(SessionClaims session, Guid? lookupId,
        Func<ShopLicenceLease, CancellationToken, Task<ErrorOr<T>>> create, CancellationToken ct)
    {
        try
        {
            var result = await transaction.RunAsync(session, create, ct);
            if (!result.IsError && lookupId is { } id)
                drafts.Remove(id);
            return result;
        }
        catch (Exception ex) when (unitOfWork.IsUniqueViolation(ex, SupplierConstraints.GstinUnique))
        {
            return Errors.Supplier.GstinAlreadyUsed;
        }
        catch (Exception ex) when (unitOfWork.IsUniqueViolation(ex, PartyGstLookupConstraints.PrimaryKey))
        {
            return Errors.Shop.GstLookupExpired;
        }
    }

    public ErrorOr<Success> StageLookup(Customer customer, SessionClaims session, Guid? lookupId) =>
        StageLookup(session, lookupId, customer.Id, customer.Gstin, GstLookupPartyType.Customer);

    public ErrorOr<Success> StageLookup(Supplier supplier, SessionClaims session, Guid? lookupId) =>
        StageLookup(session, lookupId, supplier.Id, supplier.Gstin, GstLookupPartyType.Supplier);

    private ErrorOr<Success> StageLookup(
        SessionClaims session, Guid? lookupId, Guid partyId, string? gstin, GstLookupPartyType partyType)
    {
        if (lookupId is not { } id)
            return Result.Success;

        var lookup = drafts.Find(id, session.UserId, session.SessionId);
        if (lookup?.PartyScope is not { } scope || scope.ShopId != session.ActiveShopId ||
            scope.PartyType != partyType || lookup.Gstin != gstin)
            return Errors.Shop.GstLookupExpired;

        var snapshot = partyType == GstLookupPartyType.Customer
            ? PartyGstLookupSnapshot.ForCustomer(id, scope.ShopId, partyId, lookup.Gstin, lookup.Provider,
                lookup.RetrievedAt, lookup.ResponseJson)
            : PartyGstLookupSnapshot.ForSupplier(id, scope.ShopId, partyId, lookup.Gstin, lookup.Provider,
                lookup.RetrievedAt, lookup.ResponseJson);
        snapshots.Add(snapshot);
        return Result.Success;
    }
}

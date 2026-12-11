using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Shops.GstLookup;
using Gstin = Intelibill.Domain.Common.Gstin;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Parties;

public sealed record PreparePartyGstLookup(string? Gstin, string? PartyType, SessionClaims? Session)
{
    public override string ToString() => nameof(PreparePartyGstLookup);
}

public sealed class PreparePartyGstLookupHandler(ILiveSessionAuthority authority, GstLookupPreparation preparation)
{
#pragma warning disable CA1062 // An explicit null guard on query would change exception behavior.
    [LicenceAction(LicenceAction.OperationalCapacity)]
    public async Task<ErrorOr<ShopGstLookupResult>> HandleAsync(PreparePartyGstLookup query, CancellationToken ct)
    {
        if (query.Session is not { ActiveShopId: { } shopId } session || !await authority.IsValidAsync(session, ct))
        {
            return Errors.Auth.SessionInvalidated;
        }

        GstLookupPartyType? partyType = query.PartyType switch
        {
            "customer" => GstLookupPartyType.Customer,
            "supplier" => GstLookupPartyType.Supplier,
            _ => null,
        };
        if (partyType is null)
        {
            return Errors.Party.InvalidType;
        }

        if (partyType is GstLookupPartyType.Supplier && session.ActiveShopRole != nameof(ShopRole.Owner))
        {
            return Errors.Supplier.UserIsNotOwner;
        }

        var gstin = Gstin.Normalize(query.Gstin);
        if (gstin is null || !Gstin.IsValid(gstin))
        {
            return Errors.Shop.GstLookupInvalidGstin;
        }

        return await preparation.LookupAsync(gstin, session, new(shopId, partyType.Value), ct);
    }
#pragma warning restore CA1062
}

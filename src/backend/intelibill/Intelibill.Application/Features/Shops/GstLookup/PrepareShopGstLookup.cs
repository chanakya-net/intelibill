using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Shops.Setup;
using Gstin = Intelibill.Domain.Common.Gstin;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Shops.GstLookup;

public sealed record PrepareShopGstLookup(string? Gstin, SessionClaims? Session)
{
    public override string ToString() => nameof(PrepareShopGstLookup);
}

public sealed class PrepareShopGstLookupHandler(
    ShopSetupAccess access,
    IShopRepository shops,
    IUserRepository users,
    GstLookupPreparation preparation)
{
#pragma warning disable CA1062 // An explicit null guard on query would change exception behavior.
    [LicenceAction(LicenceAction.OperationalCapacity)]
    public async Task<ErrorOr<ShopGstLookupResult>> HandleAsync(PrepareShopGstLookup query, CancellationToken ct)
    {
        if (query.Session is not { } session || !await access.IsLiveAsync(session, session.UserId, ct))
        {
            return Errors.Auth.SessionInvalidated;
        }

        var gstin = Gstin.Normalize(query.Gstin);
        if (gstin is null || !Gstin.IsValid(gstin))
        {
            return Errors.Shop.GstLookupInvalidGstin;
        }

        if (session.ActiveShopId is { } sourceShopId)
        {
            if (await access.AuthorizeAdditionalShopAsync(session, sourceShopId, ct) is { } denied)
            {
                return denied;
            }
        }
        else if (await shops.HasMembershipHistoryAsync(session.UserId, ct))
        {
            return Errors.Shop.SelectExistingShop;
        }

        var user = await users.GetByIdAsync(session.UserId, ct);
        if (user is null)
        {
            return Errors.Shop.UserNotFound;
        }

        if (session.ActiveShopId is null && user.RequiresOperatorRecovery)
        {
            return Errors.Shop.SelectExistingShop;
        }

        return await preparation.LookupAsync(gstin, session, partyScope: null, ct);
    }
#pragma warning restore CA1062
}

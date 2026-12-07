using ErrorOr;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;
using AppErrors = Intelibill.Application.Common.Errors.Errors;

namespace Intelibill.Application.Features.GstReturns.Gstr3b;

public sealed class Gstr3bAccess(
    IShopRepository shops,
    ILiveSessionAuthority sessions,
    IGstFilingProfileReader profiles)
{
    public async Task<ErrorOr<GstReturnPeriodKey>> ResolveAsync(
        Guid shopId, Guid actorUserId, Gstr3bPeriod period, CancellationToken ct)
    {
        if (await RoleDenialAsync(shopId, actorUserId, ct) is { } denial)
        {
            return denial;
        }

        var target = await ResolveTargetAsync(shopId, period, ct);
        return target.IsError ? target.Errors : target.Value.Key;
    }

    internal async Task<Error?> WriteDenialAsync(Gstr3bActor actor, CancellationToken ct) =>
        await sessions.SessionDenialAsync(actor.Session, actor.UserId, actor.ShopId, ct)
        ?? await RoleDenialAsync(actor.ShopId, actor.UserId, ct);

    internal async Task<ErrorOr<Gstr3bTarget>> ResolveTargetAsync(Guid shopId, Gstr3bPeriod period, CancellationToken ct)
    {
        if (!period.IsValid)
        {
            return AppErrors.Gstr3b.PeriodInvalid;
        }

        var shop = await shops.GetCurrentForSetupAsync(shopId, ct);
        if (shop is null)
        {
            return AppErrors.Shop.ShopNotFound;
        }

        var gstin = shop.TaxRegime == TaxRegime.Regular ? Gstin.Normalize(shop.GstNumber) : null;
        if (gstin is null || !Gstin.IsValid(gstin))
        {
            return AppErrors.Gstr3b.ShopNotRegular;
        }

        var profile = await profiles.InForceOnAsync(shopId, period.Start, ct);
        var frequency = profile?.FilingFrequency ?? GstFilingFrequency.Monthly;
        var kind = GstReturnPeriodRules.PeriodKindFor(GstReturnType.Gstr3b, frequency);
        if (period.Kind != kind || !GstReturnPeriodRules.IsApplicable(GstReturnType.Gstr3b, frequency, period.Start))
        {
            return AppErrors.Gstr3b.PeriodNotForFrequency;
        }

        var end = GstReturnPeriodRules.PeriodEndOf(kind, period.Start);
        var key = new GstReturnPeriodKey(shopId, gstin, GstReturnType.Gstr3b, kind, period.Start, end);
        return new Gstr3bTarget(key, shop.BusinessTimeZoneId);
    }

    private async Task<Error?> RoleDenialAsync(Guid shopId, Guid actorUserId, CancellationToken ct) =>
        await shops.GetActiveRoleAsync(actorUserId, shopId, ct) is ShopRole.Owner or ShopRole.Manager
            ? null
            : AppErrors.GstReturn.OwnerOrManagerRequired;
}

internal sealed record Gstr3bTarget(GstReturnPeriodKey Key, string TimeZoneId);

public sealed record Gstr3bActor(Guid ShopId, Guid UserId, SessionClaims? Session);

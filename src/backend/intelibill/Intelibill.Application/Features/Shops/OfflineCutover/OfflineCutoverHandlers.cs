using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Shops.Setup;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Shops.OfflineCutover;

public sealed record GetOfflineCutoverStatusQuery(Guid UserId, Guid ShopId)
{
    public SessionClaims? Session { get; init; }
}

public sealed record StartOfflineCutoverCommand(Guid UserId, Guid ShopId)
{
    public SessionClaims? Session { get; init; }
}

public sealed record CancelOfflineCutoverCommand(Guid UserId, Guid ShopId)
{
    public SessionClaims? Session { get; init; }
}

public sealed class GetOfflineCutoverStatusQueryHandler(
    ShopSetupAccess access,
    IShopRepository shops,
    IInvoiceLeaseRepository leases,
    TimeProvider clock)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public Task<ErrorOr<OfflineCutoverStatusDto>> HandleAsync(GetOfflineCutoverStatusQuery query, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return access.ReadAsync<OfflineCutoverStatusDto, OfflineCutoverStatusDto>(
            query.Session,
            query.UserId,
            query.ShopId,
            async (role, token) =>
            {
                if (role != ShopRole.Owner)
                {
                    return (ErrorOr<OfflineCutoverStatusDto>)Errors.Shop.UserIsNotOwner;
                }

                var shop = await shops.GetByIdAsync(query.ShopId, token);
                if (shop is null)
                {
                    return Errors.Shop.ShopNotFound;
                }

                var active = await leases.GetActiveByShopAsync(shop.Id, now, token);
                return OfflineCutoverPolicy.EvaluateStatus(shop, active, now);
            },
            (status, _) => status,
            ct);
    }
#pragma warning restore CA1062
}

public sealed class StartOfflineCutoverCommandHandler(
    ShopSetupAccess access,
    IInvoiceLeaseRepository leases,
    TimeProvider clock,
    IShopUpdatesNotifier updates)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public async Task<ErrorOr<OfflineCutoverStatusDto>> HandleAsync(StartOfflineCutoverCommand command, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var result = await access.WriteAsync<OfflineCutoverStatusDto>(
            command.Session,
            command.UserId,
            command.ShopId,
            LicenceAction.BasicShopSetup,
            async (shop, lease, token) =>
            {
                if (ShopSetupAccess.Denial(lease.CurrentDecision(), allowSetup: true) is { } denied)
                {
                    return denied;
                }

                if (shop.TaxRegime is not (TaxRegime.Regular or TaxRegime.Composition))
                {
                    shop.StartOfflineCutoverDrain(now);
                }

                var active = await leases.GetActiveByShopAsync(shop.Id, now, token);
                return OfflineCutoverPolicy.EvaluateStatus(shop, active, now);
            },
            ct);

        if (!result.IsError)
        {
            await updates.NotifyShopUpdateAsync("ShopTaxProfileChanged", command.ShopId, [], now, CancellationToken.None);
        }

        return result;
    }
#pragma warning restore CA1062
}

public sealed class CancelOfflineCutoverCommandHandler(
    ShopSetupAccess access,
    IInvoiceLeaseRepository leases,
    TimeProvider clock,
    IShopUpdatesNotifier updates)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public async Task<ErrorOr<OfflineCutoverStatusDto>> HandleAsync(CancelOfflineCutoverCommand command, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var result = await access.WriteAsync<OfflineCutoverStatusDto>(
            command.Session,
            command.UserId,
            command.ShopId,
            LicenceAction.BasicShopSetup,
            async (shop, lease, token) =>
            {
                if (ShopSetupAccess.Denial(lease.CurrentDecision(), allowSetup: true) is { } denied)
                {
                    return denied;
                }

                // Safe no-op if already activated: a stale cancellation cannot undo committed GST activation.
                shop.CancelOfflineCutoverDrain();

                var active = await leases.GetActiveByShopAsync(shop.Id, now, token);
                return OfflineCutoverPolicy.EvaluateStatus(shop, active, now);
            },
            ct);

        if (!result.IsError)
        {
            await updates.NotifyShopUpdateAsync("ShopTaxProfileChanged", command.ShopId, [], now, CancellationToken.None);
        }

        return result;
    }
#pragma warning restore CA1062
}

using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Shops.Setup;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Shops.PurchaseBasis;

public sealed class SwitchShopPurchaseBasisCommandHandler(
    ShopSetupAccess access,
    IShopRepository shops,
    IFinancialOperationExecutor operations,
    IPostingPeriodPolicy periods,
    IBusinessClock clock,
    IUnitOfWork unitOfWork)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.OperationalCapacity)]
    public async Task<ErrorOr<ShopPurchaseBasisDto>> HandleAsync(SwitchShopPurchaseBasisCommand command, CancellationToken ct)
    {
        if (await CheckOwnerAsync(command, ct) is { } denial)
        {
            return denial;
        }

        var key = FinancialOperationHasher.NormalizeKey(command.OperationKey);
        if (key is null || key.Length > OperationReceipt.MaxKeyLength)
        {
            return Errors.Operation.InvalidKey;
        }

        var scope = new FinancialOperationScope(command.ShopId, command.Operation, key)
        {
            SuspensionAction = LicenceAction.OperationalCapacity,
            RecheckReplayAuthority = token => CheckOwnerAsync(command, token),
            RecheckBeforeCommit = token => CheckOwnerAsync(command, token),
        };
        var hash = FinancialOperationHasher.Compute(new { command.Operation, command.EffectiveFrom });
        return await operations.ExecuteAsync<ShopPurchaseBasisDto>(
            scope,
            command.ActorId,
            command.ShopId,
            hash,
            token => SwitchAsync(command, token),
            ct);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<ShopPurchaseBasisDto>> SwitchAsync(SwitchShopPurchaseBasisCommand command, CancellationToken ct)
    {
        var licence = await access.EnterOwnerAsync(command.ActorId, command.ShopId, LicenceAction.OperationalCapacity, ct);
        if (licence.IsError)
        {
            return licence.Errors;
        }

        if (ShopSetupAccess.Denial(licence.Value.CurrentDecision()) is { } denial)
        {
            return denial;
        }

        if (await access.LockActorAsync(command.ActorId, false, ct) is { } busy)
        {
            return busy;
        }

        var locked = await access.LockOwnerShopAsync(command.Session!, command.ShopId, ct);
        if (locked.IsError)
        {
            return locked.Errors;
        }

        var shop = locked.Value;
        var today = clock.Today(shop.BusinessTimeZoneId);
        var effective = command.EffectiveFrom ?? today;
        if (effective < today)
        {
            return Domain.Common.Errors.ShopPurchaseBasis.EffectiveDateInvalid;
        }

        var period = await periods.AuthorizeForWriteAsync(shop.Id, today, ct);
        if (period.IsError)
        {
            return period.Errors;
        }

        var change = command.Operation switch
        {
            FinancialOperationType.SupplierPayableBasisSwitch => shop.SwitchToSupplierBills(today),
            FinancialOperationType.InventoryCostBasisSwitch => shop.ExcludeRecoverableGstFromCost(effective),
            _ => throw new ArgumentOutOfRangeException(nameof(command)),
        };
        if (change.IsError)
        {
            return change.Errors;
        }

        await unitOfWork.SaveChangesAsync(ct);
        return ShopPurchaseBasisDto.From(shop);
    }

    private async Task<Error?> CheckOwnerAsync(SwitchShopPurchaseBasisCommand command, CancellationToken ct)
    {
        if (command.Session?.ActiveShopId != command.ShopId || !await access.IsLiveAsync(command.Session, command.ActorId, ct))
        {
            return Errors.Auth.SessionInvalidated;
        }

        return await shops.GetActiveRoleAsync(command.ActorId, command.ShopId, ct) == ShopRole.Owner
            ? null : Errors.Shop.UserIsNotOwner;
    }
}

using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.GstReturns.Gstr2b.DTOs;
using Intelibill.Application.Features.GstReturns.Gstr2b.Services;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Commands;

public sealed class RematchGstr2bCommandHandler(
    Gstr2bAccess access,
    Gstr2bWriteScope writeScope,
    IShopLicenceFence licence,
    IFinancialOperationExecutor executor,
    IGstReturnPeriodRepository returns,
    IGstr2bRepository repository,
    Gstr2bPeriodSynchronizer synchronizer,
    IUnitOfWork unitOfWork,
    IBusinessClock clock)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<ErrorOr<Gstr2bImportDto>> HandleAsync(RematchGstr2bCommand command, CancellationToken ct)
    {
        if (await writeScope.CheckActorAsync(command.Actor, ct) is { } denied)
        {
            return denied;
        }

        var key = Gstr2bWriteScope.OperationKey(command.OperationId);
        if (key.IsError)
        {
            return key.Errors;
        }

        if (!command.Period.IsValidGstPeriod || command.Period.Year >= 9999)
        {
            return Errors.GstReturn.PeriodInvalid;
        }

        var shop = await access.ReadShopAsync(command.Actor.ShopId, ct);
        if (shop.IsError)
        {
            return shop.Errors;
        }

        var now = clock.UtcNow;
        ShopLicenceLease? lease = null;
        var scope = writeScope.Create(command.Actor, FinancialOperationType.Gstr2bRematch, key.Value, shop.Value,
            () => lease is not { } activeLease ? null : writeScope.CheckSource(activeLease, shop.Value, command.Period, now));
        var payload = FinancialOperationHasher.Compute(new { command.Period, shop.Value.Gstin });
        return await executor.ExecuteAsync(scope, command.Actor.UserId, shop.Value.ShopId, payload,
            token => RematchAsync(command, shop.Value, now, active => lease = active, token), ct);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<Gstr2bImportDto>> RematchAsync(
        RematchGstr2bCommand command, Gstr2bShop shop, DateTimeOffset now, Action<ShopLicenceLease> capture, CancellationToken ct)
    {
        var lease = await licence.EnterAsync(shop.ShopId, LicenceAction.SourceCorrection, ct);
        if (lease.IsError)
        {
            return lease.Errors;
        }

        capture(lease.Value);
        var filingKey = await access.FilingKeyAsync(shop, command.Period, ct);
        var locked = await returns.LockForTransitionAsync(filingKey, ct);
        if (locked.Outcome != RowLockOutcome.Acquired || locked.Period is null)
        {
            return Errors.GstReturn.Busy;
        }

        if (locked.Period.Status == GstReturnStatus.Filed)
        {
            return Domain.Common.Errors.GstReturn.AlreadyFiled;
        }

        if (writeScope.CheckSource(lease.Value, shop, command.Period, now) is { } denial)
        {
            return denial;
        }

        var period = shop.Period(command.Period);
        var current = await repository.GetCurrentForUpdateAsync(period, ct);
        if (current is null)
        {
            return Errors.Gstr2b.NotImported;
        }

        var lines = await repository.ListLinesAsync(period, current.Id, ct);
        var matched = await synchronizer.SynchronizeAsync(current, lines, command.Actor.UserId, now, ct);
        if (matched.IsError)
        {
            return matched.Errors;
        }

        current.RecordManualRematch(now);
        await unitOfWork.SaveChangesAsync(ct);
        return Gstr2bImportDto.From(current);
    }
}

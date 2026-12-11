using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.GstReturns.Gstr2b.DTOs;
using Intelibill.Application.Features.GstReturns.Gstr2b.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using CaseErrors = Intelibill.Domain.Common.Errors.Gstr2bCase;
using ReturnErrors = Intelibill.Domain.Common.Errors.GstReturn;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Commands;

public sealed class TakeGstr2bCaseActionCommandHandler(
    Gstr2bAccess access,
    Gstr2bWriteScope writeScope,
    IShopLicenceFence licence,
    IFinancialOperationExecutor executor,
    IGstReturnPeriodRepository returns,
    IGstr2bRepository repository,
    Gstr2bCaseActionVerifier verifier,
    Gstr2bPeriodSynchronizer synchronizer,
    IUnitOfWork unitOfWork,
    IBusinessClock clock)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<ErrorOr<Gstr2bCaseDto>> HandleAsync(TakeGstr2bCaseActionCommand command, CancellationToken ct)
    {
        if (await writeScope.CheckActorAsync(command.Actor, ct) is { } denied)
        {
            return denied;
        }

        if (command.Action < Gstr2bCaseAction.LinkToBill || command.Action > Gstr2bCaseAction.FlagSupplier)
        {
            return Errors.Gstr2b.UnknownAction;
        }

        if (command.Reason?.Trim() is not { Length: > 0 and <= Gstr2bMatchCase.MaxReasonLength })
        {
            return CaseErrors.ReasonRequired;
        }

        var key = Gstr2bWriteScope.OperationKey(command.OperationId);
        if (key.IsError)
        {
            return key.Errors;
        }

        var shop = await access.ReadShopAsync(command.Actor.ShopId, ct);
        if (shop.IsError)
        {
            return shop.Errors;
        }

        var target = await repository.GetCasePeriodAsync(shop.Value.ShopId, shop.Value.Gstin, command.CaseId, ct);
        if (target is null)
        {
            return Errors.Gstr2b.CaseNotFound;
        }

        var now = clock.UtcNow;
        ShopLicenceLease? lease = null;
        var scope = writeScope.Create(command.Actor, FinancialOperationType.Gstr2bCaseAction, key.Value, shop.Value,
            () => lease is not { } activeLease ? null : writeScope.CheckSource(activeLease, shop.Value, target.ReturnPeriod, now));
        var payload = FinancialOperationHasher.Compute(new
        {
            command.CaseId,
            command.ExpectedVersion,
            command.Action,
            Reason = command.Reason.Trim(),
            command.SupplierBillId,
            command.Gstr2bLineId,
            command.IneligibilityReason,
            shop.Value.Gstin,
        });
        var intent = new CaseIntent(command, target, shop.Value, key.Value, now);
        return await executor.ExecuteAsync(scope, command.Actor.UserId, command.CaseId, payload,
            token => ApplyAsync(intent, active => lease = active, token), ct);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<Gstr2bCaseDto>> ApplyAsync(CaseIntent intent, Action<ShopLicenceLease> capture, CancellationToken ct)
    {
        var (command, period, shop, operationId, now) = intent;
        var lease = await licence.EnterAsync(shop.ShopId, LicenceAction.SourceCorrection, ct);
        if (lease.IsError)
        {
            return lease.Errors;
        }

        capture(lease.Value);

        var filing = await LockFilingAndCheckSourceAsync(intent, lease.Value, ct);
        if (filing.IsError)
        {
            return filing.Errors;
        }

        var source = await LockImportAndCaseAsync(intent, ct);
        if (source.IsError)
        {
            return source.Errors;
        }

        var (current, item) = source.Value;
        var before = item.Status;
        var applied = await verifier.ApplyAsync(command, current, item, now, ct);
        if (applied.IsError)
        {
            return applied.Errors;
        }

        repository.AddCaseEvent(Gstr2bMatchCaseEvent.Record(
            item, (command.Action, before), (command.Actor.UserId, command.Reason?.Trim()), item.LinkedSupplierBillId, operationId, now));
        if (command.Action is Gstr2bCaseAction.LinkToBill or Gstr2bCaseAction.BookNewBill)
        {
            var lines = await repository.ListLinesAsync(period, current.Id, ct);
            var rematched = await synchronizer.SynchronizeAsync(current, lines, command.Actor.UserId, now, ct);
            if (rematched.IsError)
            {
                return rematched.Errors;
            }
        }

        try
        {
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (unitOfWork.IsConcurrencyConflict(ex))
        {
            return Errors.Gstr2b.CaseVersionConflict;
        }

        return Gstr2bCaseDto.From(item);
    }

    private sealed record CaseIntent(
        TakeGstr2bCaseActionCommand Command, Gstr2bPeriodKey Period, Gstr2bShop Shop, string OperationId, DateTimeOffset Now);

    private async Task<ErrorOr<(Gstr2bImport Import, Gstr2bMatchCase Case)>> LockImportAndCaseAsync(
        CaseIntent intent,
        CancellationToken ct)
    {
        var command = intent.Command;
        var period = intent.Period;
        var current = await repository.GetCurrentForUpdateAsync(period, ct);
        if (current is null)
        {
            return Errors.Gstr2b.NotImported;
        }

        var item = await repository.GetCaseForUpdateAsync(period, command.CaseId, ct);
        if (item is null)
        {
            return Errors.Gstr2b.CaseNotFound;
        }

        if (item.Version != command.ExpectedVersion)
        {
            return Errors.Gstr2b.CaseVersionConflict;
        }

        return (current, item);
    }

    private async Task<ErrorOr<Success>> LockFilingAndCheckSourceAsync(
        CaseIntent intent,
        ShopLicenceLease lease,
        CancellationToken ct)
    {
        var (_, period, shop, _, now) = intent;
        var filingKey = await access.FilingKeyAsync(shop, period.ReturnPeriod, ct);
        var locked = await returns.LockForTransitionAsync(filingKey, ct);
        if (locked.Outcome != RowLockOutcome.Acquired || locked.Period is null)
        {
            return Errors.GstReturn.Busy;
        }

        if (locked.Period.Status == GstReturnStatus.Filed)
        {
            return ReturnErrors.AlreadyFiled;
        }

        if (writeScope.CheckSource(lease, shop, period.ReturnPeriod, now) is { } denial)
        {
            return denial;
        }

        return Result.Success;
    }
}

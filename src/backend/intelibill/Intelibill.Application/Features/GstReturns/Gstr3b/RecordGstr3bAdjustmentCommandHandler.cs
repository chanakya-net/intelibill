using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Operations;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr3b;

public sealed record RecordGstr3bAdjustmentCommand(
    Gstr3bActor Actor, string? OperationId, Gstr3bPeriod Period, Gstr3bRowCode Row,
    Gstr3bAdjustmentBasis Basis, Gstr3bAmounts Amounts, string? Reason, Guid? RcmDocumentId = null,
    string? OffsetReference = null);

public sealed class RecordGstr3bAdjustmentCommandHandler(
    Gstr3bAccess access,
    Gstr3bWriteScope writeScope,
    IShopLicenceFence licence,
    IFinancialOperationExecutor operations,
    IGstReturnPeriodRepository periods,
    IGstr3bAdjustmentRepository adjustments,
    IUnitOfWork unitOfWork,
    TimeProvider clock)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<ErrorOr<Gstr3bAdjustmentDto>> HandleAsync(RecordGstr3bAdjustmentCommand command, CancellationToken ct)
    {
        if (await access.WriteDenialAsync(command.Actor, ct) is { } denial)
        {
            return denial;
        }

        var operationKey = Gstr3bWriteScope.OperationKey(command.OperationId);
        if (operationKey.IsError)
        {
            return operationKey.Errors;
        }

        if (!Gstr3bWriteScope.CanStoreReason(command.Reason))
        {
            return Domain.Common.Errors.Gstr3bAdjustment.ReasonRequired;
        }

        var target = await access.ResolveTargetAsync(command.Actor.ShopId, command.Period, ct);
        if (target.IsError)
        {
            return target.Errors;
        }

        var requestHash = FinancialOperationHasher.Compute(new
        {
            target.Value.Key.Gstin,
            target.Value.Key.PeriodStart,
            target.Value.Key.PeriodKind,
            command.Row,
            command.Basis,
            TaxableValue = FinancialOperationHasher.NormalizeAmount(command.Amounts.TaxableValue),
            Igst = FinancialOperationHasher.NormalizeAmount(command.Amounts.Igst),
            Cgst = FinancialOperationHasher.NormalizeAmount(command.Amounts.Cgst),
            Sgst = FinancialOperationHasher.NormalizeAmount(command.Amounts.Sgst),
            Cess = FinancialOperationHasher.NormalizeAmount(command.Amounts.Cess),
            Reason = command.Reason?.Trim(),
            command.RcmDocumentId,
            OffsetReference = command.OffsetReference?.Trim(),
        });

        var now = Gstr3bWriteScope.Timestamp(clock);
        ShopLicenceLease? lease = null;
        var scope = writeScope.Create(command.Actor, FinancialOperationType.Gstr3bAdjustment, operationKey.Value, target.Value,
            () => lease is { } active ? writeScope.SourceDenial(active, target.Value) : null);
        return await operations.ExecuteAsync(scope, command.Actor.UserId, command.Actor.ShopId, requestHash,
            token => RecordAsync(command, target.Value, now, active => lease = active, token), ct);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<Gstr3bAdjustmentDto>> RecordAsync(
        RecordGstr3bAdjustmentCommand command, Gstr3bTarget target, DateTimeOffset now,
        Action<ShopLicenceLease> capture, CancellationToken ct)
    {
        var admission = await licence.EnterAsync(command.Actor.ShopId, LicenceAction.SourceCorrection, ct);
        if (admission.IsError)
        {
            return admission.Errors;
        }

        capture(admission.Value);
        // The executor holds the receipt before the licence fence and the filing period lock.
        var locked = await periods.LockForTransitionAsync(target.Key, ct);
        if (locked.Outcome != RowLockOutcome.Acquired || locked.Period is null)
        {
            return Errors.GstReturn.Busy;
        }

        if (locked.Period.Status == GstReturnStatus.Filed)
        {
            return Domain.Common.Errors.GstReturn.AlreadyFiled;
        }

        if (writeScope.SourceDenial(admission.Value, target) is { } denial)
        {
            return denial;
        }

        var adjustment = Gstr3bAdjustment.Record((command.Actor.ShopId, locked.Period.Id),
            (command.Row, command.Basis, command.Amounts), command.Reason, (command.Actor.UserId, now),
            command.RcmDocumentId, command.OffsetReference);
        if (adjustment.IsError)
        {
            return adjustment.Errors;
        }

        if (adjustment.Value.RcmDocumentId is { } sourceId)
        {
            // A source can be claimed in a later return, so different period locks alone cannot prevent a duplicate.
            if (await adjustments.LockRcmSourceAsync(target.Key, sourceId, ct) != RowLockOutcome.Acquired)
            {
                return Errors.GstReturn.Busy;
            }

            var eligible = await adjustments.ValidateRcmOffsetAsync(target.Key, sourceId, adjustment.Value.Amounts, ct);
            if (eligible.IsError)
            {
                return eligible.Errors;
            }
        }

        await adjustments.AddAsync(adjustment.Value, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return Gstr3bAdjustmentDto.From(adjustment.Value);
    }
}

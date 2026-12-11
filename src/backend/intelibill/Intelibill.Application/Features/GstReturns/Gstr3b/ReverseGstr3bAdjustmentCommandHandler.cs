using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Operations;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.GstReturns.Gstr3b;

public sealed record ReverseGstr3bAdjustmentCommand(Gstr3bActor Actor, string? OperationId, Guid AdjustmentId, string? Reason);

public sealed class ReverseGstr3bAdjustmentCommandHandler(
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
    public async Task<ErrorOr<Gstr3bAdjustmentDto>> HandleAsync(ReverseGstr3bAdjustmentCommand command, CancellationToken ct)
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

        var source = await adjustments.GetAsync(command.Actor.ShopId, command.AdjustmentId, ct);
        if (source is null)
        {
            return Errors.Gstr3b.AdjustmentNotFound;
        }

        var period = new Gstr3bPeriod(source.Period.PeriodStart, source.Period.PeriodKind);
        var target = await access.ResolveTargetAsync(command.Actor.ShopId, period, ct);
        if (target.IsError)
        {
            return target.Errors;
        }

        if (target.Value.Key != source.Period)
        {
            return Errors.Gstr3b.AdjustmentNotFound;
        }

        var now = Gstr3bWriteScope.Timestamp(clock);
        ShopLicenceLease? lease = null;
        var scope = writeScope.Create(command.Actor, FinancialOperationType.Gstr3bAdjustmentReversal, operationKey.Value, target.Value,
            () => lease is { } active ? writeScope.SourceDenial(active, target.Value) : null);
        var hash = FinancialOperationHasher.Compute(new { command.AdjustmentId, Reason = command.Reason?.Trim() });
        return await operations.ExecuteAsync(scope, command.Actor.UserId, command.AdjustmentId, hash,
            token => ReverseAsync(command, source.Adjustment, target.Value, now, active => lease = active, token), ct);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<Gstr3bAdjustmentDto>> ReverseAsync(
        ReverseGstr3bAdjustmentCommand command, Gstr3bAdjustment original, Gstr3bTarget target, DateTimeOffset now,
        Action<ShopLicenceLease> capture, CancellationToken ct)
    {
        var admission = await licence.EnterAsync(command.Actor.ShopId, LicenceAction.SourceCorrection, ct);
        if (admission.IsError)
        {
            return admission.Errors;
        }

        capture(admission.Value);
        // The period lock serializes reversal checks with other adjustments and filing.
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

        var reversal = original.CreateReversal(command.Actor.UserId, now, command.Reason);
        if (reversal.IsError)
        {
            return reversal.Errors;
        }

        if (original.RcmDocumentId is { } sourceId
            && await adjustments.LockRcmSourceAsync(target.Key, sourceId, ct) != RowLockOutcome.Acquired)
        {
            return Errors.GstReturn.Busy;
        }

        if (await adjustments.HasReversalAsync(command.Actor.ShopId, locked.Period.Id, original.Id, ct))
        {
            return Errors.Gstr3b.AdjustmentAlreadyReversed;
        }

        await adjustments.AddAsync(reversal.Value, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return Gstr3bAdjustmentDto.From(reversal.Value);
    }
}

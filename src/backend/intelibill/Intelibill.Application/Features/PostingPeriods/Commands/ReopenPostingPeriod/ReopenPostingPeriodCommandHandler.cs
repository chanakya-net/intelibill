using ErrorOr;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.PostingPeriods.DTOs;
using Intelibill.Application.Features.PostingPeriods.Services;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using AppErrors = Intelibill.Application.Common.Errors.Errors;

namespace Intelibill.Application.Features.PostingPeriods.Commands.ReopenPostingPeriod;

/// <summary>
/// Reopens a closed month. Owner only, with a reason and an operation key.
/// If covered by any filed GST return, requires explicit acknowledgement and records a
/// <see cref="GstReturnEventAction.PostingReopenAcknowledged"/> event on each covering filed return.
/// </summary>
public sealed class ReopenPostingPeriodCommandHandler(
    IShopRepository shopRepository,
    IPostingPeriodRepository periodRepository,
    IGstReturnPeriodRepository gstReturnPeriodRepository,
    IFinancialOperationExecutor operationExecutor,
    IUnitOfWork unitOfWork,
    IBusinessClock businessClock,
    ILiveSessionAuthority authority)
{
    private static readonly ReopenPostingPeriodCommandValidator Validator = new();

#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<ErrorOr<PostingPeriodDto>> HandleAsync(
        ReopenPostingPeriodCommand command,
        CancellationToken cancellationToken)
    {
        var validation = Validator.Validate(command);
        if (!validation.IsValid)
        {
            return validation.Errors.Select(e => Error.Validation(e.ErrorCode, e.ErrorMessage)).ToList();
        }

        var runner = new PostingPeriodTransitionRunner(
            shopRepository,
            periodRepository,
            operationExecutor,
            unitOfWork,
            businessClock,
            authority);

        return await runner.RunAsync(
            new(
                FinancialOperationType.PostingPeriodReopen,
                command.ShopId,
                command.ActorUserId,
                command.PeriodStart,
                command.Reason,
                command.OperationKey),
            command.Session,
            (period, now, _, ct) => ReopenUnderLockAsync(command, period, now, ct),
            cancellationToken,
            command.AcknowledgeFiledReturn);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<PostingPeriodEvent>> ReopenUnderLockAsync(
        ReopenPostingPeriodCommand command,
        PostingPeriod period,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (period.State == PostingPeriodState.Open)
        {
            return Errors.PostingPeriod.AlreadyOpen;
        }

        // Lock order: posting period row is already locked FOR UPDATE by the runner; now lock covering
        // filed GST returns FOR SHARE.
        var filedCovering = await LockFiledCoveringReturnsAsync(command.ShopId, period.StartDate, ct);
        if (filedCovering.IsError)
        {
            return filedCovering.Errors;
        }

        if (filedCovering.Value.Count > 0 && !command.AcknowledgeFiledReturn)
        {
            return AppErrors.GstReturn.PostingMonthFiled(period.StartDate);
        }

        var reopened = period.Reopen(command.ActorUserId, now, command.Reason);
        if (reopened.IsError)
        {
            return reopened.Errors;
        }

        foreach (var filedReturn in filedCovering.Value)
        {
            var ackEvent = filedReturn.RecordPostingReopenAcknowledged(command.Reason, command.ActorUserId, now);
            await gstReturnPeriodRepository.AddEventAsync(ackEvent, ct);
        }

        return reopened.Value;
    }

    private async Task<ErrorOr<IReadOnlyList<GstReturnPeriod>>> LockFiledCoveringReturnsAsync(
        Guid shopId,
        DateOnly monthStart,
        CancellationToken ct)
    {
        var shop = await shopRepository.GetByIdAsync(shopId, ct);
        var gstin = shop is not null && shop.TaxRegime == TaxRegime.Regular
            ? Gstin.Normalize(shop.GstNumber)
            : null;
        if (gstin is null || !Gstin.IsValid(gstin))
        {
            return Array.Empty<GstReturnPeriod>();
        }

        var locked = await gstReturnPeriodRepository.LockFiledCoveringAsync(shopId, gstin, monthStart, ct);
        if (locked.Outcome == RowLockOutcome.TimedOut)
        {
            return AppErrors.GstReturn.Busy;
        }

        return locked.Periods.ToList();
    }
}

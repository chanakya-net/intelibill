using ErrorOr;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Features.Tills.Commands.CloseTill;
using Intelibill.Application.Features.Tills.Commands.ReviewTillClose;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using TillErrors = Intelibill.Application.Common.Errors.Errors.Till;
using Intelibill.Application.Common.Errors;

namespace Intelibill.Application.Features.Tills.Services;

public sealed partial class TillLifecycleService
{
#pragma warning disable CA1062 // An explicit null guard on command would change exception behavior.
    public async Task<ErrorOr<TillSessionDto>> CloseAsync(CloseTillCommand command, CancellationToken ct)
    {
        var validation = Validate(command, new CloseTillCommandValidator());
        if (validation.Count != 0)
        {
            return validation;
        }

        var authorized = await AuthorizeSessionAsync(
            command.ShopId,
            command.ActorUserId,
            command.SessionId,
            command.OverrideReason,
            ct,
            terminal: true);
        if (authorized.IsError)
        {
            return authorized.Errors;
        }
        // Requested overdue finalization is a manager action, including saved replay.
        if (command.FinalizeOverdue && !IsManager(await shops.GetActiveRoleAsync(command.ActorUserId, command.ShopId, ct)))
        {
            return TillErrors.Forbidden;
        }

        var access = await ReceiptAccessAsync(
            command.ShopId,
            command.ActorUserId,
            FinancialOperationType.TillClose,
            command.OperationKey,
            ct);
        if (access.IsError)
        {
            return access.Errors;
        }

        return await executor.ExecuteAsync<TillSessionDto>(
            new(
                command.ShopId,
                FinancialOperationType.TillClose,
                command.OperationKey.Trim())
            { SuspensionAction = LicenceAction.TillCompletion },
                command.ActorUserId,
                command.SessionId,
                FinancialOperationHasher.Compute(
                    new
                    {
                        command.ActorUserId,
                        command.SessionId,
                        CountedCash = FinancialOperationHasher.NormalizeAmount(command.CountedCash),
                        Reason = command.Reason?.Trim(),
                        command.ExpectedVersion,
                        OverrideReason = command.OverrideReason?.Trim(),
                        command.FinalizeOverdue
                    }),
                token => LockAndCloseTillAsync(command, authorized, token), ct);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<TillSessionDto>> LockAndCloseTillAsync(
        CloseTillCommand command,
        ErrorOr<TillSession> authorized,
        CancellationToken token)
    {
        var licence = await LockLicencePeriodAndTillGateAsync(command.ShopId, authorized.Value, token);
        if (licence.IsError)
        {
            return licence.Errors;
        }

        var locked = await LockSessionAsync(command.ShopId, command.SessionId, token);
        if (locked.IsError)
        {
            return locked.Errors;
        }

        var session = locked.Value;
        var auth = await AuthorizeTerminalAsync(
            command.ShopId,
            command.ActorUserId,
            session.CashierId,
            command.OverrideReason,
            token);
        if (auth.IsError)
        {
            return auth.Errors;
        }

        if (session.Version != command.ExpectedVersion)
        {
            return TillErrors.VersionConflict;
        }

        if (session.State != TillSessionState.Open)
        {
            return TillErrors.Closed;
        }

        var role = await shops.GetActiveRoleAsync(command.ActorUserId, command.ShopId, token);
        if (command.FinalizeOverdue && !IsManager(role))
        {
            return TillErrors.Forbidden;
        }

        var today = clock.Today(session.BusinessTimeZoneId);
        if (today > session.BusinessDate && (!command.FinalizeOverdue || !IsManager(role)))
        {
            return TillErrors.Overdue;
        }

        var totals = await tills.GetTotalsAsync(command.ShopId, session.Id, token);
        if (licence.Value.CurrentDecision().EnforcedDenial() is { } currentDenial)
        {
            return currentDenial;
        }

        var closed = session.Close(totals, command.CountedCash, command.ActorUserId, clock.UtcNow, today,
            command.Reason, role == ShopRole.Staff, command.FinalizeOverdue, command.OverrideReason);
        if (closed.IsError)
        {
            return closed.Errors;
        }

        await tills.AddCloseAsync(closed.Value, token);
        await work.SaveChangesAsync(token);
        return await builder.BuildAsync(session, token);
    }

#pragma warning disable CA1062 // An explicit null guard on command would change exception behavior.
    public async Task<ErrorOr<TillSessionDto>> ReviewAsync(ReviewTillCloseCommand command, CancellationToken ct)
    {
        var validation = Validate(command, new ReviewTillCloseCommandValidator());
        if (validation.Count != 0)
        {
            return validation;
        }

        if (!IsManager(await shops.GetActiveRoleAsync(command.ActorUserId, command.ShopId, ct)))
        {
            return TillErrors.Forbidden;
        }

        var session = await tills.GetSessionAsync(command.ShopId, command.SessionId, ct);
        if (session is null)
        {
            return TillErrors.SessionNotFound;
        }

        var access = await ReceiptAccessAsync(
            command.ShopId,
            command.ActorUserId,
            FinancialOperationType.TillCloseReview,
            command.OperationKey,
            ct);
        if (access.IsError)
        {
            return access.Errors;
        }

        return await executor.ExecuteAsync<TillSessionDto>(
            new(
                command.ShopId,
                FinancialOperationType.TillCloseReview,
                command.OperationKey.Trim())
            { SuspensionAction = LicenceAction.TillCompletion },
                command.ActorUserId, command.SessionId, FinancialOperationHasher.Compute(new
                {
                    command.ActorUserId,
                    command.SessionId,
                    Reason = command.Reason.Trim(),
                    command.ExpectedVersion
                }),
                token => LockAndReviewCloseAsync(command, session, token), ct);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<TillSessionDto>> LockAndReviewCloseAsync(
        ReviewTillCloseCommand command,
        TillSession session,
        CancellationToken token)
    {
        var licence = await LockLicencePeriodAndTillGateAsync(command.ShopId, session, token);
        if (licence.IsError)
        {
            return licence.Errors;
        }

        var locked = await LockSessionAsync(command.ShopId, command.SessionId, token);
        if (locked.IsError)
        {
            return locked.Errors;
        }

        session = locked.Value;
        if (!IsManager(await shops.GetActiveRoleAsync(command.ActorUserId, command.ShopId, token)))
        {
            return TillErrors.Forbidden;
        }

        if (session.Version != command.ExpectedVersion)
        {
            return TillErrors.VersionConflict;
        }

        var close = await tills.GetCloseAsync(command.ShopId, session.Id, token);
        if (close is null || !close.AwaitingReview)
        {
            return Error.Conflict("Till.ReviewNotRequired", "There is no variance awaiting review.");
        }

        if (await tills.GetReviewAsync(command.ShopId, close.Id, token) is not null)
        {
            return Errors.Till.AlreadyReviewed;
        }

        if (licence.Value.CurrentDecision().EnforcedDenial() is { } currentDenial)
        {
            return currentDenial;
        }

        var review = TillCloseReview.Record(close, command.ActorUserId, clock.UtcNow, command.Reason);
        if (review.IsError)
        {
            return review.Errors;
        }

        await tills.AddReviewAsync(review.Value, token);
        await work.SaveChangesAsync(token);
        return await builder.BuildAsync(session, token);
    }

    private async Task<ErrorOr<ShopLicenceLease>> LockLicencePeriodAndTillGateAsync(
        Guid shopId,
        TillSession authorizedSession,
        CancellationToken token)
    {
        var licence = await licenceFence.EnterAsync(shopId, LicenceAction.TillCompletion, token);
        if (licence.IsError)
        {
            return licence.Errors;
        }

        if (licence.Value.CurrentDecision().EnforcedDenial() is { } denied)
        {
            return denied;
        }

        if (!await policy.IsEnabledAsync(shopId, token))
        {
            return TillErrors.Disabled;
        }

        var fence = await periods.AuthorizeForWriteAsync(shopId, authorizedSession.BusinessDate, token);
        if (fence.IsError)
        {
            return fence.Errors;
        }

        var gate = await posting.GateAsync(shopId, token);
        if (gate.IsError)
        {
            return gate.Errors;
        }

        if (!gate.Value)
        {
            return TillErrors.Disabled;
        }

        return licence;
    }
}

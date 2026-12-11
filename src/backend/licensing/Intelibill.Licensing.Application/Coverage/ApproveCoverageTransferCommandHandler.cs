using System.Text.Json.Serialization;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record TransferApprovalRequest(Guid OperationKey, string Reason, string ExpectedReviewDigest,
    string Treatment, DateTimeOffset CutoverAt, DateTimeOffset PaidThroughAt, bool AcknowledgedAllocation,
    bool AcknowledgedPermitsAndUnknownQueues, bool AcknowledgedHistoricalBillsStay);

public sealed record TransferApproval(Guid TransferId, Guid OperationKey, string State, string? OutcomeReason,
    DateTimeOffset CutoverAt, DateTimeOffset PaidThroughAt);
public sealed record StoredTransferApproval(Guid Actor, string Hash, TransferApproval Approval, bool Created = false);

/// <summary>
/// Approves a coverage transfer for a Licensing Manager with recent MFA. A committed replay is answered first; the
/// review is then read again and must match what the caller approved, the merchant must confirm the shop's owner in a
/// signed exchange, and the decision is recorded in its own transaction before the merchant proof's deadline.
/// </summary>
public sealed class ApproveCoverageTransferCommandHandler(ICoverageTransferApprovalStore store,
    ICoverageReplacementExceptionStore transactions, CoverageTransferAuthority authority, ApplicationClock clock)
{
    public async Task<ErrorOr<StoredTransferApproval>> Handle(ApproveCoverageTransferCommand command, CancellationToken ct)
    {
        var (caller, source, transfer, request) = command;
        if (request is not
            {
                AcknowledgedAllocation: true, AcknowledgedHistoricalBillsStay: true,
                AcknowledgedPermitsAndUnknownQueues: true
            } || request.OperationKey == Guid.Empty ||
            CoverageTransfersV1.NormalizeReason(request.Reason) is not { } reason)
        {
            return Errors.Coverage.TransferInvalid;
        }

        request = request with { Reason = reason };
        var hash = CheckoutOrdersV1.Digest("coverage-transfer-approval/1", source, transfer, request);
        var prior = await InScopeAsync<StoredTransferApproval?>(caller, source, true,
            async token => await store.LookupAsync(source, request.OperationKey, token), ct);
        if (prior.IsError)
        {
            return prior.Errors;
        }

        if (prior.Value is { } saved)
        {
            return CoverageTransferApprovals.Replay(saved, caller, transfer, hash);
        }

        var preview = await InScopeAsync(caller, source, false, token => store.ReviewAsync(source, transfer, token), ct);
        if (preview.IsError)
        {
            return preview.Errors;
        }

        var p = preview.Value;
        if (p.Blocker is not null || p.ReviewDigest != request.ExpectedReviewDigest || p.Treatment != request.Treatment ||
            p.CutoverAt != request.CutoverAt || p.SourcePaidThroughAt != request.PaidThroughAt)
        {
            return Errors.Coverage.TransferChanged;
        }

        var check = await authority.CheckForReviewAsync(transfer, p.ProposalRevision, p.TermsDigest, ct);
        if (check.Outcome == CoverageTransferReviewOutcome.Unavailable)
        {
            return Errors.Coverage.TransferAuthorityUnavailable;
        }

        if (check.Observation is not { MerchantProof: not null, ProofDeadline: { } deadline } observation)
        {
            return Errors.Coverage.TransferChanged;
        }

        return await InScopeAsync<StoredTransferApproval>(caller, source, true, async token =>
        {
            var auth = await CoverageAdminAuthority.LockProviderAndAuthorizeAsync(transactions, clock.Time, caller, true, token);
            if (auth.Error is { } denied)
            {
                return denied;
            }

            var decision = await store.DecideAsync(caller, p, observation, (request, hash), auth.MfaVerifiedAt!.Value, token);
            if (clock.Time.GetUtcNow() >= deadline)
            {
                return Errors.Coverage.TransferChanged;
            }

            return decision;
        }, ct);
    }

    private Task<ErrorOr<T>> InScopeAsync<T>(AdminSessionCaller caller, Guid source, bool recentMfa,
        Func<CancellationToken, Task<ErrorOr<T>>> work, CancellationToken ct) =>
        transactions.InAdminTransactionAsync<T>(async token =>
        {
            if ((await CoverageAdminAuthority.LockProviderAndAuthorizeAsync(transactions, clock.Time, caller, recentMfa, token)).Error
                is { } denied)
            {
                return denied;
            }

            await transactions.EnterAdminAsync(caller.AdminId, caller.SessionId, source, token);
            var result = await work(token);
            if ((await CoverageAdminAuthority.LockProviderAndAuthorizeAsync(transactions, clock.Time, caller, recentMfa, token)).Error
                is { } ended)
            {
                return ended;
            }

            return result;
        }, ct);
}

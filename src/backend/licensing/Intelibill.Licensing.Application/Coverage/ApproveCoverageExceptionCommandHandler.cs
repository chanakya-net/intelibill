using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>
/// Provider approval of an early coverage-replacement exception.
/// Live Licensing Manager identity/session and recent MFA are re-verified before any receipt lookup,
/// after the billing-account lock wait and again before commit. An identical actor/account/key/digest
/// returns the original receipt ahead of current-version checks; mismatched payload or another actor
/// fails without disclosing the stored decision.
/// </summary>
public sealed class ApproveCoverageExceptionCommandHandler(
    ICoverageReplacementExceptionStore store, SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<CoverageExceptionApprovalOutcome>> Handle(ApproveCoverageExceptionCommand command,
        CancellationToken ct)
    {
        var (caller, account, exceptionId, request) = command;
        return store.InAdminTransactionAsync<CoverageExceptionApprovalOutcome>(async token =>
        {
            var initial = await CoverageAdminAuthority.LockProviderAndAuthorizeAsync(store, clocks.Session, caller, recentMfa: true, token);
            if (initial.Error is { } denied)
            {
                return denied;
            }

            var reason = ValidateRequest(account, exceptionId, request);
            if (reason is null)
            {
                return Errors.Coverage.ExceptionInvalid;
            }

            var digest = PayloadDigest(account, exceptionId, request!, reason);

            await store.EnterAdminAsync(caller.AdminId, caller.SessionId, account, token);
            await store.LockAccountAsync(account, token);
            var afterLock = await CoverageAdminAuthority.LockProviderAndAuthorizeAsync(
                store,
                clocks.Session,
                caller,
                recentMfa: true,
                token);
            if (afterLock.Error is { } expired)
            {
                return expired;
            }

            var now = BusinessNow();
            if (await store.FindApprovalByKeyAsync(account, request!.OperationKey, now, token) is { } prior)
            {
                return prior.AdminId == caller.AdminId && prior.ExceptionId == exceptionId && prior.PayloadDigest == digest
                    ? new CoverageExceptionApprovalOutcome(prior.View, Created: false)
                    : Errors.Coverage.ExceptionPayloadMismatch;
            }

            var previewResult = await store.PreviewAdminAsync(account, exceptionId, now, token);
            if (previewResult.IsError)
            {
                return previewResult.Errors;
            }

            var preview = previewResult.Value;
            if (PreviewRefusal(preview, request) is { } refusal)
            {
                return refusal;
            }

            var saved = await store.RecordApprovalAndQueuePrepareAsync(
                (account, exceptionId),
                (caller, afterLock.MfaVerifiedAt!.Value, afterLock.AuthorizedAt!.Value, now),
                (request, reason, digest),
                preview,
                token);
            if (saved.IsError)
            {
                return saved.Errors;
            }

            var finalAuth = await CoverageAdminAuthority.LockProviderAndAuthorizeAsync(
                store,
                clocks.Session,
                caller,
                recentMfa: true,
                token);
            if (finalAuth.Error is { } lost)
            {
                return lost;
            }

            return new CoverageExceptionApprovalOutcome(saved.Value, Created: true);
        }, ct);
    }

    private static Error? PreviewRefusal(AdminCoverageExceptionPreviewV1 preview, ApproveCoverageReplacementRequestV1 request)
    {
        if (!MatchesPreview(preview, request))
        {
            return Errors.Coverage.ExceptionChanged;
        }

        if (!preview.CanApprove)
        {
            return Errors.Coverage.ExceptionConsentsRequired;
        }

        return null;
    }

    private static string? ValidateRequest(Guid account, Guid exceptionId, ApproveCoverageReplacementRequestV1? r)
    {
        if (r is not { Confirmed: true, AcknowledgedPermitsAndUnknownQueues: true } ||
            account == Guid.Empty || exceptionId == Guid.Empty || r.OperationKey == Guid.Empty ||
            r.ExpectedProposalRevision <= 0 || r.ExpectedGrantVersion < 0 ||
            !EntitlementSnapshotsV1.IsDigest(r.ExpectedSourceHash) ||
            !EntitlementSnapshotsV1.IsDigest(r.ExpectedTermsDigest) ||
            !CoverageReplacementExceptionsV1.IsDisposition(r.Disposition))
        {
            return null;
        }

        return CoverageReplacementExceptionsV1.NormalizeReason(r.Reason);
    }

    private static bool MatchesPreview(AdminCoverageExceptionPreviewV1 p, ApproveCoverageReplacementRequestV1 r) =>
        p.ProposalRevision == r.ExpectedProposalRevision &&
        p.SourceHash == r.ExpectedSourceHash &&
        p.TermsDigest == r.ExpectedTermsDigest &&
        p.GrantScopeVersion == r.ExpectedGrantVersion &&
        p.OverlapDisposition == r.Disposition;

    private static string PayloadDigest(Guid account, Guid exceptionId, ApproveCoverageReplacementRequestV1 r, string reason) =>
        CheckoutOrdersV1.Digest("coverage-replacement-exception-approval/1", new
        {
            account,
            exceptionId,
            r.OperationKey,
            r.ExpectedProposalRevision,
            r.ExpectedSourceHash,
            r.ExpectedTermsDigest,
            r.ExpectedGrantVersion,
            r.Disposition,
            reason,
            r.AcknowledgedPermitsAndUnknownQueues,
            r.Confirmed,
        });

    private DateTimeOffset BusinessNow() => SubscriptionStatusProjection.EvaluationInstant(clocks.Status);
}

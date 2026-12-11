using ErrorOr;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Refunds;

/// <summary>
/// Reviews a refund amount and access treatment against the payment's ledger and the account's current coverage: shared
/// by the approval preview and the approval, which also passes the reviewed version and digest it expects. Writes nothing.
/// </summary>
public sealed class RefundApprovalReviews(IRefundApprovalStore store, RefundApprovalClocks clocks)
{
    internal async Task<ErrorOr<RefundApprovalPreview>> ReviewAsync(
        RefundApprovalSource source,
        (long Amount, string Treatment, DateTimeOffset? EffectiveAt) terms,
        CancellationToken ct,
        long? expectedVersion = null,
        string? expectedDigest = null)
    {
        var (amount, treatment, effectiveAt) = terms;
        var ledger = await store.LedgerAsync(source.AccountId, source.ConfirmationId, ct);
        var at = Now();
        var target = await store.TargetAsync(source, at, ct);
        var access = RefundAccessPolicy.Impact(target, treatment, effectiveAt, at);
        // A reviewed preview that no longer matches is stale before any amount or treatment judgement.
        var digest = access is null ? null : RefundAccessPolicy.Digest(source, target, access, amount, ledger);
        if (expectedVersion is { } version && (version != ledger.Revision || digest != expectedDigest))
        {
            return Errors.Refund.PreviewStale;
        }

        if (access is null)
        {
            return Errors.Refund.AccessTreatmentUnavailable;
        }

        var remaining = source.PaymentAmountPaise - ledger.OccupiedPaise;
        if (amount > source.RequestedAmountPaise || amount > remaining)
        {
            return Errors.Refund.AmountExceedsRemaining(remaining);
        }

        return new RefundApprovalPreview(source.AccountId, source.RefundRequestId, source.OrderId, source.ConfirmationId,
            RefundRequestsV1.Requested, source.PaymentAmountPaise, source.RequestedAmountPaise, ledger.OccupiedPaise,
            remaining, amount, remaining - amount, source.Currency, source.AttemptId is null ? "Manual" : "Online",
            source.ProviderId, source.ProviderAccountId, source.Environment, source.ConfigurationVersion,
            source.RefundPolicyVersion, ledger.Revision, digest!, access)
        { Target = target, ReviewedAt = at };
    }

    private DateTimeOffset Now() => BillingAccountRules.StorageInstant(clocks.Lifecycle.GetUtcNow());
}

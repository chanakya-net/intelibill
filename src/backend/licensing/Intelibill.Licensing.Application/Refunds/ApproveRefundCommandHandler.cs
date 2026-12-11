using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Entitlements;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Refunds;

/// <summary>
/// Approves one refund request under live Billing authority and recent MFA. The amount is reserved under the account
/// fence and the original payment's receipt lock, capped by the request and by what the verified receipt still has
/// free; the explicit access decision is recorded separately in the same transaction. Authorization precedes replay.
/// Nothing is dispatched to a provider here and no access changes unless the operator chose an effective treatment.
/// </summary>
public sealed class ApproveRefundCommandHandler(IManualPaymentStore admins, IRefundApprovalStore store,
    IEntitlementPublisher publisher, RefundApprovalClocks clocks, RefundApprovalReviews reviews)
{
    public Task<ErrorOr<RefundApprovalOutcome>> Handle(ApproveRefundCommand message, CancellationToken ct)
    {
        var (caller, account, request, command) = message;
        return admins.InManualScopeAsync<RefundApprovalOutcome>(caller, (account, Guid.Empty), recentMfa: true,
            lockAccount: true, (mfa, token) => ApproveLockedAsync(caller, account, request, command, mfa, token), ct);
    }

    private async Task<ErrorOr<RefundApprovalOutcome>> ApproveLockedAsync(AdminSessionCaller caller, Guid account,
        Guid request, ApproveRefund? command, DateTimeOffset mfa, CancellationToken ct)
    {
        if (command is null || command.OperationKey == Guid.Empty
            || !RefundApprovalRules.HasDates(command.Treatment, command.EffectiveAt)
            || command.AmountPaise is <= 0 or > CheckoutOrdersV1.MaxPaise || command.ExpectedVersion is null or < 0 || !command.Confirmed
            || command.EffectiveAt is { } at && at != BillingAccountRules.StorageInstant(at)
            || !CheckoutOrdersV1.IsHash(command.ImpactDigest)
            || RefundRequestsV1.NormalizeReason(command.Reason) is not { } reason)
        {
            return Errors.Refund.ApprovalInvalid;
        }

        // An exact replay answers with the saved receipt before any current balance or version is consulted.
        var hash = RefundApprovalRules.PayloadHash(request, command, reason);
        if (await store.FindAsync(account, command.OperationKey, ct) is { } prior)
        {
            return prior.Receipt.RefundRequestId == request && prior.Receipt.AdminId == caller.AdminId
                && prior.PayloadHash == hash ? new RefundApprovalOutcome(prior.Receipt, false)
                : Errors.Refund.ApprovalPayloadMismatch;
        }

        if (await store.SourceAsync(account, request, ct) is not { } source)
        {
            return Errors.Refund.RequestNotFound;
        }

        // Lock the original payment first, then read its ledger in a subsequent statement.
        await store.LockReceiptAsync(source.ConfirmationId, ct);
        var authorized = BillingAccountRules.StorageInstant(clocks.Session.GetUtcNow());
        if (!new ProviderActor(caller.AdminId, mfa).HasRecentMfa(authorized))
        {
            return Errors.ManualPayment.RecentMfaRequired;
        }

        if ((await store.SourceAsync(account, request, ct))!.Decided)
        {
            return Errors.Refund.AlreadyDecided;
        }

        var review = await reviews.ReviewAsync(source, (command.AmountPaise, command.Treatment!, command.EffectiveAt), ct,
            command.ExpectedVersion, command.ImpactDigest);
        if (review.IsError)
        {
            return review.Errors;
        }

        var preview = review.Value;
        var decided = preview.ReviewedAt;
        var receipt = new RefundApprovalReceipt(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), account, request,
            source.OrderId, source.ConfirmationId, command.OperationKey, RefundRequestsV1.Pending, command.AmountPaise,
            source.RequestedAmountPaise, source.PaymentAmountPaise, preview.RemainingAmountPaise,
            preview.ProposedRemainingAmountPaise, source.Currency, preview.ReceiptVersion + 1, caller.AdminId, mfa,
            decided, reason, preview.Access);
        var target = preview.Access.Treatment == RefundApprovalRules.Preserve ? null : preview.Target;
        if (!await store.SaveAsync(new(source, receipt, caller.SessionId, authorized, hash, preview.ImpactDigest,
            target?.TermRevision + 1), ct))
        {
            return Errors.Refund.VerifiedPaymentMissing;
        }

        if (target is not null && source.AttemptId is null)
        {
            foreach (var shop in target.Shops)
            {
                await publisher.PublishAsync(account, shop.ShopId, ct, decided);
            }
        }

        return new RefundApprovalOutcome(receipt, true);
    }
}

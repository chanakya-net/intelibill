using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Refunds;

/// <summary>
/// Records one refund request against a verified payment confirmation under live billing membership and the account
/// lock. Authorization precedes replay; a request never approves a refund, calls a gateway or alters access.
/// </summary>
public sealed class CreateRefundRequestCommandHandler(IBillingDelegationAccess access, IRefundRequestStore store,
    CheckoutClock clock)
{
    public Task<ErrorOr<RefundRequestV1>> Handle(CreateRefundRequestCommand message, CancellationToken ct)
    {
        var (proof, account, request) = message;
        return access.ExecuteAsync<RefundRequestV1>(proof, async (_, token) =>
        {
            if (!request.HasValidIdentity() || RefundRequestsV1.NormalizeReason(request.Reason) is not { } reason)
            {
                return Errors.Billing.RefundRequestInvalid;
            }

            if (!request.HasValidAmount())
            {
                return Errors.Billing.RefundAmountInvalid;
            }

            var hash = RefundRequestsV1.CreateHash(request.OrderId, request.ConfirmationId, request.AmountPaise, reason);
            if (await store.FindAsync(account, request.OperationKey, token) is { } prior)
            {
                return prior.ActorId == proof.ActorId && prior.RequestHash == hash
                    ? prior.Request : Errors.Billing.OperationPayloadMismatch;
            }

            if (await store.PaymentAsync(account, request.OrderId, request.ConfirmationId, token) is not { } payment)
            {
                return Errors.Billing.RefundPaymentNotFound;
            }

            if (payment.Currency != "INR" || payment.AmountPaise <= 0 ||
                request.AmountPaise > payment.AmountPaise - payment.OccupiedAmountPaise)
            {
                return Errors.Billing.RefundAmountInvalid;
            }

            var now = BillingAccountRules.StorageInstant(clock.Time.GetUtcNow());
            var created = new RefundRequestV1(Guid.NewGuid(), account, request.OrderId, request.ConfirmationId,
                RefundRequestsV1.Requested, request.AmountPaise, payment.AmountPaise, payment.Currency, reason, now);
            await store.SaveAsync(created, payment, (proof.ActorId, request.OperationKey, hash, proof.ReplayId), token);
            var saved = await store.FindAsync(account, request.OperationKey, token);
            return saved is null ? Errors.Billing.DelegationUnavailable : saved.Request;
        }, ct);
    }
}

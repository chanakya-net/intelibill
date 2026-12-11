using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

public sealed class AcceptCheckoutOrderCommandHandler(IBillingDelegationAccess access, ICheckoutOrderStore store,
    CheckoutClock clock)
{
    public Task<ErrorOr<CheckoutQuoteV1>> Handle(AcceptCheckoutOrderCommand message, CancellationToken ct)
    {
        var (proof, account, order, request) = message;
        return access.ExecuteAsync<CheckoutQuoteV1>(proof, async (_, token) =>
        {
            var hash = CheckoutOrdersV1.AcceptHash(order, request);
            var replay = await store.FindAcceptanceAsync(account, request.OperationKey, token);
            if (replay is not null && (replay.ActorId != proof.ActorId || replay.OrderId != order || replay.RequestHash != hash))
            {
                return Errors.Billing.OperationPayloadMismatch;
            }

            if (!request.IsValid())
            {
                return Errors.Billing.CheckoutInvalid;
            }

            var retained = await store.FindAsync(account, order, false, token);
            if (retained is null)
            {
                return Errors.Billing.CheckoutNotFound;
            }

            var quote = retained.Quote;
            if (!await store.MayAccessQuoteAsync(quote, proof.ActorId, token))
            {
                return Errors.Billing.AccountAccessDenied;
            }

            if (replay is not null)
            {
                return quote;
            }

            if (quote.Acceptance is not null)
            {
                return Errors.Billing.CheckoutAlreadyAccepted;
            }

            if (!MatchesReview(quote, request))
            {
                return Errors.Billing.CheckoutSourceChanged;
            }

            var now = BillingAccountRules.StorageInstant(clock.Time.GetUtcNow());
            if (now >= quote.ExpiresAt)
            {
                return Errors.Billing.CheckoutExpired;
            }

            if (!await CheckoutRenewalPolicy.SourceIsCurrentAsync(store, quote, now, token))
            {
                return Errors.Billing.CheckoutSourceChanged;
            }

            if (!CheckoutRenewalPolicy.WindowOpen(quote, now))
            {
                return Errors.Billing.CheckoutExpired;
            }

            if (now < quote.CreatedAt)
            {
                return Errors.Billing.CheckoutSourceChanged;
            }

            var acceptance = new CheckoutAcceptanceV1(request.OperationKey, quote.Revision, quote.SnapshotHash, now);
            return await store.AcceptAsync(quote, acceptance, (proof.ActorId, proof.RequestId, proof.ReplayId), hash, token) == 1
                ? quote with { Acceptance = acceptance } : Errors.Billing.AccountAccessDenied;
        }, ct);
    }

    private static bool MatchesReview(CheckoutQuoteV1 quote, AcceptCheckoutQuoteV1 request) =>
        quote.Revision == request.ExpectedRevision && quote.SnapshotHash == request.SnapshotHash &&
        quote.CustomerTermsVersion == request.CustomerTermsVersion && quote.RefundPolicyVersion == request.RefundPolicyVersion;
}

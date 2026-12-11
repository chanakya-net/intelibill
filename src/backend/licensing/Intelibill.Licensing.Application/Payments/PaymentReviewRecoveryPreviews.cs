using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// Whether a payment review case can recover its accepted terms, and the fulfilment decision it would take: shared by
/// the case read and the recovery decision. Reads the review funding and the order's frozen shops; writes nothing.
/// </summary>
public sealed class PaymentReviewRecoveryPreviews(IPaymentReviewDecisionStore reviews, ICheckoutOrderStore orders,
    FulfilPaidOrderOperation fulfilment)
{
    internal async Task<PaymentReviewRecoveryPreview> PreviewAsync(Guid account, UnmatchedPayment review,
        CheckoutQuoteV1 quote, StoredPaymentAttempt? attempt, CancellationToken ct)
    {
        if (review.Classification is not ("CoverageChanged" or "RestorationPending"))
        {
            return new(null, review.Classification, null);
        }

        if (!CheckoutRenewalPolicy.Payable(quote) || quote.Acceptance!.AcceptedAt >= quote.ExpiresAt)
        {
            return new(null, "AcceptedTermsUnavailable", null);
        }

        var source = await CheckoutRenewalPolicy.SourceAsync(orders, quote, ct);
        var frozen = await orders.ReviewShopsAsync(quote.AccountId, quote.OrderId, ct);
        var revisions = quote.TermId is { } term ? await orders.WithdrawnRevisionsAsync(account, term, ct) : [];
        var equivalent = PaymentReviewRecoveryPolicy.Equivalent(quote, source, frozen, revisions);
        if (equivalent is null)
        {
            return new(null, "CoverageChanged", null);
        }

        if (await reviews.FindFundingAsync(account, review, ct) is not { } timing)
        {
            return new(null, "CaptureTimeUnproven", null);
        }

        var decision = await fulfilment.DecideReviewAsync(quote, review, equivalent, timing, attempt, ct);
        return decision.Term is null ? new(null, decision.ReviewReason, null) : new(equivalent.Hash(), null, decision);
    }
}

internal sealed record PaymentReviewRecoveryPreview(string? SourceHash, string? Blocker,
    FulfilPaidOrderOperation.PaidOrderDecision? Decision);

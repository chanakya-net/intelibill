using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// Reads one payment review case under live payment authority and recent MFA, with the recovery preview while the case
/// is undecided.
/// </summary>
public sealed class ReadPaymentReviewQueryHandler(IPaymentReviewDecisionStore reviews, ICheckoutOrderStore orders,
    IPaymentStore payments, PaymentReviewRecoveryPreviews previews)
{
    public Task<ErrorOr<PaymentReviewDetail>> Handle(ReadPaymentReviewQuery message, CancellationToken ct)
    {
        var (caller, account, id, after) = message;
        return reviews.InReviewScopeAsync<PaymentReviewDetail>(caller, account, true, async (_, token) =>
        {
            if (await reviews.FindCaseAsync(account, id, token) is not { } review)
            {
                return Errors.PaymentReview.CaseNotFound;
            }

            await reviews.UseReviewOrderAsync(review.OrderId, token);
            if (await orders.FindAsync(account, review.OrderId, false, token) is not { Quote: var quote })
            {
                return Errors.PaymentReview.CaseNotFound;
            }

            var decision = await reviews.FindDecisionAsync(account, id, false, token);
            var attempt = review.AttemptId is { } attemptId
                ? await payments.FindAttemptAsync(account, attemptId, false, token)
                : null;
            var preview = decision is null ? await previews.PreviewAsync(account, review, quote, attempt, token) : null;
            return new PaymentReviewDetail(review, decision?.Version ?? 0, decision, quote,
                await orders.PageAsync(account, quote.OrderId, after, token),
                attempt?.Pin.ProviderAccountId ?? review.ReceivingAccountId, attempt?.Pin.Environment ?? review.Environment,
                attempt?.Pin.ConfigurationVersion ?? review.ConfigurationVersion, preview?.SourceHash, preview?.Blocker,
                preview?.Decision?.Term?.StartsAt, preview?.Decision?.Term?.EndsAt,
                await reviews.FindReferencesAsync(account, id, token));
        }, ct);
    }
}

using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Payments;

public sealed partial class DecidePaymentReviewCommandHandler
{
    private async Task<ErrorOr<PaymentReviewOutcome>> RecoverLockedAsync(Guid account, UnmatchedPayment review,
        ReviewPaymentCommand command, PaymentReviewDecision decision, AdminSessionCaller caller, CancellationToken ct)
    {
        await reviews.UseReviewOrderAsync(review.OrderId, ct);
        if (await orders.FindAsync(account, review.OrderId, false, ct) is not { Quote: var quote })
        {
            return Errors.PaymentReview.CaseNotFound;
        }

        var attempt = review.AttemptId is { } id ? await payments.FindAttemptAsync(account, id, false, ct) : null;
        // The recovered term must be fulfilled from the case's own receipt: its attempt, or else its manual receipt.
        if (review.AttemptId is not null && attempt is null)
        {
            return Errors.PaymentReview.RecoveryUnavailable;
        }

        var preview = await previews.PreviewAsync(account, review, quote, attempt, ct);
        if (preview.Decision?.Term is not { } term)
        {
            return Errors.PaymentReview.RecoveryUnavailable;
        }

        if (preview.SourceHash != command.SourceHash)
        {
            return Errors.PaymentReview.CaseVersionConflict;
        }

        var recovered = decision with { TermId = term.TermId, Disposition = "AcceptedTermsRecovered" };
        await reviews.SaveDecisionAsync(
            (account, review.OrderId),
            caller,
            recovered,
            command,
            (quote.SourceHash, PaymentReviewRecoveryPolicy.Version),
            ct);
        await reviews.UseReviewFundingAsync(review, ct);
        var fulfilled = await fulfilment.FulfilAsync(quote, preview.Decision, attempt, review.ManualReceiptId, ct);
        if (fulfilled.IsError)
        {
            return fulfilled.Errors;
        }

        return new PaymentReviewOutcome(recovered, true);
    }
}

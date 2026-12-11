using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// Records a decision on one payment review case under live payment authority and recent MFA. An exact replay answers
/// with the saved decision; recovering accepted terms fulfils them from the case's own receipt.
/// </summary>
public sealed partial class DecidePaymentReviewCommandHandler(IPaymentReviewDecisionStore reviews, ICheckoutOrderStore orders,
    IPaymentStore payments, FulfilPaidOrderOperation fulfilment, PaymentReviewRecoveryPreviews previews, CheckoutClock clock)
{
    public Task<ErrorOr<PaymentReviewOutcome>> Handle(DecidePaymentReviewCommand message, CancellationToken ct)
    {
        var (caller, account, id, command) = message;
        return reviews.InReviewScopeAsync<PaymentReviewOutcome>(caller, account, true, (mfa, token) =>
            DecideLockedAsync(caller, account, id, command, mfa, token), ct);
    }

    private async Task<ErrorOr<PaymentReviewOutcome>> DecideLockedAsync(AdminSessionCaller caller, Guid account, Guid id,
        ReviewPaymentCommand? command, DateTimeOffset mfa, CancellationToken ct)
    {
        if (command is null || !Valid(command))
        {
            return Errors.PaymentReview.InvalidDecision;
        }

        if (await reviews.FindDecisionAsync(account, command.OperationKey, true, ct) is { } prior)
        {
            return prior.CaseId == id && prior.AdminId == caller.AdminId && await reviews.SameDecisionAsync(account, prior, command, ct)
                ? new PaymentReviewOutcome(prior, false) : Errors.PaymentReview.OperationPayloadMismatch;
        }

        if (await reviews.FindCaseAsync(account, id, ct) is not { } review)
        {
            return Errors.PaymentReview.CaseNotFound;
        }

        if (command.ExpectedVersion != 0 || await reviews.FindDecisionAsync(account, id, false, ct) is not null)
        {
            return Errors.PaymentReview.CaseVersionConflict;
        }

        var disposition = command.Action == "ReferForRefundReview" ? "RefundReviewPending" : "NoAccessDecisionRecorded";
        var decision = new PaymentReviewDecision(review.CaseId, command.OperationKey, 1, command.Action, disposition,
            caller.AdminId, BillingAccountRules.StorageInstant(clock.Time.GetUtcNow()), mfa, command.Reason.Trim(),
            command.Evidence.Trim(), null);
        if (command.Action == "RecoverAcceptedTerms")
        {
            return await RecoverLockedAsync(account, review, command, decision, caller, ct);
        }

        await reviews.SaveDecisionAsync((account, review.OrderId), caller, decision, command, (null, null), ct);
        return new PaymentReviewOutcome(decision, true);
    }

    private static bool Valid(ReviewPaymentCommand command) =>
        command.OperationKey != Guid.Empty && command.ExpectedVersion >= 0 &&
        (command.Action is "RecordNoAccessDecision" or "ReferForRefundReview" && command.SourceHash is null ||
            command.Action == "RecoverAcceptedTerms" && command.SourceHash is { Length: 64 } hash && hash.All(char.IsAsciiHexDigitLower)) &&
        ValidText(command.Reason, 400) && ValidText(command.Evidence, 400);

    private static bool ValidText(string? text, int limit) =>
        text is not null && text.Length <= limit && text.Trim().Length > 0 && !text.Any(char.IsControl);
}

public sealed record PaymentReviewOutcome(PaymentReviewDecision Decision, bool Created);

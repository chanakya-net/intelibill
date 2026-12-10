using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>Recovers the caller's own decision on a payment review case under live payment authority.</summary>
public sealed class RecoverPaymentReviewDecisionQueryHandler(IPaymentReviewDecisionStore reviews)
{
    public Task<ErrorOr<PaymentReviewDecision>> Handle(RecoverPaymentReviewDecisionQuery message, CancellationToken ct)
    {
        var (caller, account, id, key) = message;
        return reviews.InReviewScopeAsync<PaymentReviewDecision>(caller, account, false, async (_, token) =>
        {
            var decision = await reviews.FindDecisionAsync(account, key, true, token);
            return decision is { } prior && prior.CaseId == id && prior.AdminId == caller.AdminId
                ? prior : Errors.PaymentReview.OperationNotFound;
        }, ct);
    }
}

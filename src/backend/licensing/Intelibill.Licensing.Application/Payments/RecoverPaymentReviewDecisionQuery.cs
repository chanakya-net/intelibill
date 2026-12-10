using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>The caller's own decision on a payment review case, saved under <paramref name="Key"/>.</summary>
public sealed record RecoverPaymentReviewDecisionQuery(AdminSessionCaller Caller, Guid Account, Guid Case, Guid Key)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RecoverPaymentReviewDecisionQuery);
}

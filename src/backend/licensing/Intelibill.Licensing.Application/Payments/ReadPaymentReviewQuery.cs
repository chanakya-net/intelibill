using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>One payment review case with its order, decision and recovery preview; the order's shops page after a cursor.</summary>
public sealed record ReadPaymentReviewQuery(AdminSessionCaller Caller, Guid Account, Guid Case, Guid? After)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadPaymentReviewQuery);
}

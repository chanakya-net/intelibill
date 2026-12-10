using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>The account's payment review cases, optionally for one order, after a cursor.</summary>
public sealed record ListPaymentReviewsQuery(AdminSessionCaller Caller, Guid Account, Guid? Order, Guid? After)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ListPaymentReviewsQuery);
}

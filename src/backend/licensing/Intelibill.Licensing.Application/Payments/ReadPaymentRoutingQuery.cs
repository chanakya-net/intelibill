using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>The provider pin of one order's payment attempt and whether it can still be served.</summary>
public sealed record ReadPaymentRoutingQuery(AdminSessionCaller Caller, Guid Account, Guid Order)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadPaymentRoutingQuery);
}

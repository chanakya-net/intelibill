using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Status;

/// <summary>
/// One page of the merchant's subscription status read of <paramref name="Account"/>, after <paramref name="After"/>
/// when given, under the verified delegation.
/// </summary>
public sealed record ReadCustomerAccountStatusQuery(VerifiedBillingDelegation Proof, Guid Account, Guid? After)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadCustomerAccountStatusQuery);
}

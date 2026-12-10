using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>The change stamps the verified delegation <paramref name="Proof"/> may observe.</summary>
public sealed record ReadBillingChangeStampsQuery(VerifiedBillingDelegation Proof)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadBillingChangeStampsQuery);
}

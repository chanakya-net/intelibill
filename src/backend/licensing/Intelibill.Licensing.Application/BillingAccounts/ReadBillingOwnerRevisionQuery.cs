using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>The owner revision of the account the verified delegation names.</summary>
public sealed record ReadBillingOwnerRevisionQuery(VerifiedBillingDelegation Proof)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadBillingOwnerRevisionQuery);
}

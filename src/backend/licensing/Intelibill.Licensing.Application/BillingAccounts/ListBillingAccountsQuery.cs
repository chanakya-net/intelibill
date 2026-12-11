using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>One page of the delegated actor's billing accounts, after <paramref name="After"/> when given.</summary>
public sealed record ListBillingAccountsQuery(VerifiedBillingDelegation Proof, Guid? After)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ListBillingAccountsQuery);
}

using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>One page of the account roster, after <paramref name="After"/> when given.</summary>
public sealed record ReadBillingRosterQuery(VerifiedBillingDelegation Proof, Guid? After)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadBillingRosterQuery);
}

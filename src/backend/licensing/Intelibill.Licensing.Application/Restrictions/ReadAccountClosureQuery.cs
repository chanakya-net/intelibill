using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>The closure state of account <paramref name="Account"/>.</summary>
public sealed record ReadAccountClosureQuery(VerifiedBillingDelegation Proof, Guid Account)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadAccountClosureQuery);
}

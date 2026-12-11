using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Trials;

/// <summary>Whether <paramref name="Shop"/> may start a trial now, under the verified actor-scoped delegation.</summary>
public sealed record PreviewShopTrialQuery(VerifiedBillingDelegation Proof, Guid Shop)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(PreviewShopTrialQuery);
}

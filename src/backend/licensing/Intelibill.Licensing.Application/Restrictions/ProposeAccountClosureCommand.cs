using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>The billing owner's proposal to close account <paramref name="Account"/>.</summary>
public sealed record ProposeAccountClosureCommand(VerifiedBillingDelegation Proof, Guid Account, ProposeAccountClosureV1 Input)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ProposeAccountClosureCommand);
}

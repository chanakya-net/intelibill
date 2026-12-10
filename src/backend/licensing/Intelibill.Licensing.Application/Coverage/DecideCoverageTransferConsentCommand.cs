using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>A billing owner's accept or revoke of one consent <paramref name="Purpose"/> of a coverage transfer.</summary>
public sealed record DecideCoverageTransferConsentCommand(VerifiedBillingDelegation Proof, Guid Account, Guid Transfer,
    string Purpose, string Kind, CoverageTransferDecisionV1 Decision)
{
    /// <summary>The proof and the decision are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(DecideCoverageTransferConsentCommand);
}

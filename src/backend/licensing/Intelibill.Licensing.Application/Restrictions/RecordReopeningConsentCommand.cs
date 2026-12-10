using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>The owner's consent to reopening closure <paramref name="Closure"/> of shop <paramref name="Shop"/>.</summary>
public sealed record RecordReopeningConsentCommand(VerifiedBillingDelegation Proof, Guid Shop, Guid Closure,
    ReopeningOwnerRequestV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RecordReopeningConsentCommand);
}

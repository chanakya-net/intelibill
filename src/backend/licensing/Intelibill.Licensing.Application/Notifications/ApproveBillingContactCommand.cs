using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Notifications;

/// <summary>The approval of a billing contact for the account, under the verified delegation <paramref name="Proof"/>.</summary>
public sealed record ApproveBillingContactCommand(VerifiedBillingDelegation Proof, Guid Account, ApproveBillingContactRequestV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ApproveBillingContactCommand);
}

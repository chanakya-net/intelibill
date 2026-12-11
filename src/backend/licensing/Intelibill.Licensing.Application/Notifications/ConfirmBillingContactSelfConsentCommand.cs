using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Notifications;

/// <summary>The holder's verification and opt-in for the billing contact <paramref name="Contact"/>.</summary>
public sealed record ConfirmBillingContactSelfConsentCommand(VerifiedBillingDelegation Proof, Guid Contact,
    ConfirmBillingContactConsentRequestV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ConfirmBillingContactSelfConsentCommand);
}

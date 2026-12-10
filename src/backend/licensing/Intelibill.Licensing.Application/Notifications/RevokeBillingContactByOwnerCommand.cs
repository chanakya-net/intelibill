using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Notifications;

/// <summary>The account's revocation of its billing contact <paramref name="Contact"/>.</summary>
public sealed record RevokeBillingContactByOwnerCommand(VerifiedBillingDelegation Proof, Guid Account, Guid Contact,
    RevokeBillingContactRequestV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RevokeBillingContactByOwnerCommand);
}

using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>The Billing Owner's proposal to transfer ownership of <paramref name="Account"/>.</summary>
public sealed record IssueBillingOwnershipTransferCommand(
    VerifiedBillingDelegation Proof,
    Guid Account,
    IssueBillingOwnershipTransferV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(IssueBillingOwnershipTransferCommand);
}

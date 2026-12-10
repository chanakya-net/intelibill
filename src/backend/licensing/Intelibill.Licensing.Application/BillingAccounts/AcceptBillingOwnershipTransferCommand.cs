using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>The prospective owner's acceptance of ownership transfer <paramref name="Transfer"/>.</summary>
public sealed record AcceptBillingOwnershipTransferCommand(
    VerifiedBillingDelegation Proof,
    Guid Transfer,
    AcceptBillingOwnershipTransferV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(AcceptBillingOwnershipTransferCommand);
}

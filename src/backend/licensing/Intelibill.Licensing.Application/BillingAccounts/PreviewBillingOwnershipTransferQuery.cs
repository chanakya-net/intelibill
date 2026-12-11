using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>The proposal of ownership transfer <paramref name="Transfer"/>, as its prospective owner sees it.</summary>
public sealed record PreviewBillingOwnershipTransferQuery(VerifiedBillingDelegation Proof, Guid Transfer)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(PreviewBillingOwnershipTransferQuery);
}

using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>A one-use proof for invitation <paramref name="InvitationId"/>, for the delegated actor.</summary>
public sealed record IssueBillingInvitationProofCommand(VerifiedBillingDelegation Proof, Guid InvitationId)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(IssueBillingInvitationProofCommand);
}

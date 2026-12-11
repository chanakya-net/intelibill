using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>The issue of a billing invitation in the account the verified delegation names.</summary>
public sealed record IssueBillingInvitationCommand(VerifiedBillingDelegation Proof, IssueBillingInvitationV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(IssueBillingInvitationCommand);
}

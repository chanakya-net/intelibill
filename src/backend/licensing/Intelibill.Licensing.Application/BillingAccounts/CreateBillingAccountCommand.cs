using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>The explicit creation of a billing account owned by the delegated actor.</summary>
public sealed record CreateBillingAccountCommand(VerifiedBillingDelegation Proof, CreateBillingAccountRequestV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(CreateBillingAccountCommand);
}

using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Refunds;

/// <summary>A refund request against a verified payment confirmation, or the replay of an earlier one.</summary>
public sealed record CreateRefundRequestCommand(VerifiedBillingDelegation Proof, Guid Account, CreateRefundRequestV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(CreateRefundRequestCommand);
}

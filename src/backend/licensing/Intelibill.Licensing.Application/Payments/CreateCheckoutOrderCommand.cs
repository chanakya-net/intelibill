using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>A checkout quote for the named shops of <paramref name="Account"/>, or the replay of an earlier one.</summary>
public sealed record CreateCheckoutOrderCommand(VerifiedBillingDelegation Proof, Guid Account, CreateCheckoutQuoteV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(CreateCheckoutOrderCommand);
}

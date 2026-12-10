using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>A payment attempt for <paramref name="Order"/>, or the replay of an earlier one.</summary>
public sealed record StartCheckoutPaymentCommand(VerifiedBillingDelegation Proof, Guid Account, Guid Order, StartCheckoutPaymentV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(StartCheckoutPaymentCommand);
}

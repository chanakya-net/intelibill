using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Subscriptions;

/// <summary>The checkout order of the reviewed capacity-increase quote <paramref name="Quote"/>.</summary>
public sealed record ConvertCapacityQuoteCommand(VerifiedBillingDelegation Proof, Guid Account, Guid Term, Guid Quote,
    ConvertCapacityQuoteV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ConvertCapacityQuoteCommand);
}

using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>A request that a replacement shop start before <paramref name="Term"/>'s renewal, for provider review.</summary>
public sealed record RequestCoverageReplacementExceptionCommand(VerifiedBillingDelegation Proof, Guid Account, Guid Term,
    RequestCoverageReplacementExceptionV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RequestCoverageReplacementExceptionCommand);
}

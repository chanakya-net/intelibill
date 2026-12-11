using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>A merchant's page of its order history, under the verified delegation <paramref name="Proof"/>.</summary>
public sealed record ReadMerchantOrderLookupQuery(VerifiedBillingDelegation Proof, MerchantOrderLookupV1 Input)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadMerchantOrderLookupQuery);
}

using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// A provider's page of one billing lookup <paramref name="Kind"/> (<c>accounts</c>, <c>orders</c> or <c>shops</c>),
/// within <paramref name="Account"/> when the lookup is scoped to one.
/// </summary>
public sealed record ReadProviderBillingLookupQuery(AdminSessionCaller Caller, string Kind, Guid? Account,
    BillingLookupRequestV1? Request)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadProviderBillingLookupQuery);
}

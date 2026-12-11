using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>A provider's request for the names and references of billing accounts and orders it already holds ids for.</summary>
public sealed record ReadBillingDescriptorsQuery(AdminSessionCaller Caller, BillingDescriptorRequest? Request)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadBillingDescriptorsQuery);
}

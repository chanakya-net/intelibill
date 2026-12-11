using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Notifications;

/// <summary>A shop's current licence notices, under the verified delegation <paramref name="Proof"/>.</summary>
public sealed record ReadShopLicenseNoticesQuery(VerifiedBillingDelegation Proof, Guid Shop, Guid? After)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadShopLicenseNoticesQuery);
}

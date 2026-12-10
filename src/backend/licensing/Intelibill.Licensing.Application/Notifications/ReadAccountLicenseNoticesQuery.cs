using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Notifications;

/// <summary>A billing account's current licence notices, under the verified delegation <paramref name="Proof"/>.</summary>
public sealed record ReadAccountLicenseNoticesQuery(VerifiedBillingDelegation Proof, Guid Account, Guid? After)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadAccountLicenseNoticesQuery);
}

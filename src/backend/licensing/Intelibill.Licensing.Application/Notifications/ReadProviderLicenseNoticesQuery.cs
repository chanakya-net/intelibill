using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Notifications;

/// <summary>The provider preview of the account's licence notices, after the job <paramref name="After"/> when given.</summary>
public sealed record ReadProviderLicenseNoticesQuery(AdminSessionCaller Caller, Guid Account, Guid? After)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadProviderLicenseNoticesQuery);
}

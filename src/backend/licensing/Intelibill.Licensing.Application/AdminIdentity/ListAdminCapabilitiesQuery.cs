namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>A Platform Owner's page of administrators, after the <paramref name="After"/> administrator id.</summary>
public sealed record ListAdminCapabilitiesQuery(AdminSessionCaller Caller, Guid? After)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ListAdminCapabilitiesQuery);
}

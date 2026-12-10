namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// A Platform Owner's change to <paramref name="TargetId"/>'s capabilities; <paramref name="Request"/> is null when the
/// body was not readable JSON.
/// </summary>
public sealed record UpdateAdminCapabilitiesCommand(AdminSessionCaller Caller, Guid TargetId, AdminCapabilityUpdate? Request)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(UpdateAdminCapabilitiesCommand);
}

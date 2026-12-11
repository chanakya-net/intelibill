namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// The caller revokes one of its own device sessions, <paramref name="SessionId"/>, for the submitted reason (null when
/// the body gave none).
/// </summary>
public sealed record RevokeAdminDeviceSessionCommand(AdminSessionCaller Caller, Guid SessionId, string? Reason)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RevokeAdminDeviceSessionCommand);
}

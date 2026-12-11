namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// A sign-out with what the browser still held: its refresh credential and the session its access token names, either
/// possibly absent.
/// </summary>
public sealed record SignOutAdminCommand(string? RefreshCredential, AdminSessionCaller? Access)
{
    /// <summary>The credential and session are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(SignOutAdminCommand);
}

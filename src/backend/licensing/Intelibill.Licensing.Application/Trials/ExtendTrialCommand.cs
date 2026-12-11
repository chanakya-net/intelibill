using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Trials;

/// <summary>
/// The confirmed extension of a shop's previewed trial; <paramref name="Request"/> is null when the body was not readable JSON.
/// </summary>
public sealed record ExtendTrialCommand(AdminSessionCaller Caller, Guid Account, Guid Shop, ConfirmTrialExtensionV1? Request)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ExtendTrialCommand);
}

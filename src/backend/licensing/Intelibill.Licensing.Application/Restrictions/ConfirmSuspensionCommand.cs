using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>
/// The confirmed suspension of an account or a shop; <paramref name="Request"/> is null when the body was not readable JSON.
/// </summary>
public sealed record ConfirmSuspensionCommand(AdminSessionCaller Caller, Guid Account, SuspendAccessCommand? Request)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ConfirmSuspensionCommand);
}

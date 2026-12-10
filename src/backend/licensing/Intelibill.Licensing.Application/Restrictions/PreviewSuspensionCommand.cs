using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>
/// A preview of suspending an account or a shop; <paramref name="Selection"/> is null when the body was not readable JSON.
/// </summary>
public sealed record PreviewSuspensionCommand(AdminSessionCaller Caller, Guid Account, SuspensionSelection? Selection)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(PreviewSuspensionCommand);
}

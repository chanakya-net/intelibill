using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>
/// The confirmed release of the account's suspension <paramref name="Id"/>; <paramref name="Request"/> is null when the
/// body was not readable JSON.
/// </summary>
public sealed record ConfirmSuspensionReleaseCommand(AdminSessionCaller Caller, Guid Account, Guid Id, ReleaseSuspensionCommand? Request)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ConfirmSuspensionReleaseCommand);
}

using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Grants;

/// <summary>
/// The confirmed grant of previewed complimentary access; <paramref name="Request"/> is null when the body was not
/// readable JSON.
/// </summary>
public sealed record GrantComplimentaryAccessCommand(AdminSessionCaller Caller, Guid Account, ConfirmComplimentaryGrantV1? Request)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(GrantComplimentaryAccessCommand);
}

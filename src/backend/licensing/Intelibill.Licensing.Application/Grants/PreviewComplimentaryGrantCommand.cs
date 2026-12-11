using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Grants;

/// <summary>
/// A preview of complimentary access for an account; <paramref name="Draft"/> is null when the body was not readable JSON.
/// </summary>
public sealed record PreviewComplimentaryGrantCommand(AdminSessionCaller Caller, Guid Account, ComplimentaryGrantDraftV1? Draft)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(PreviewComplimentaryGrantCommand);
}

using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>
/// The reviewed reopening of a closed shop; <paramref name="Request"/> is null when the body was not readable JSON.
/// </summary>
public sealed record ConfirmReopeningCommand(AdminSessionCaller Caller, Guid Account, Guid Closure, Guid Shop,
    ReviewReopeningCommand? Request)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ConfirmReopeningCommand);
}

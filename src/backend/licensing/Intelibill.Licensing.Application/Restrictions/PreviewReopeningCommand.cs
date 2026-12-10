using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>
/// A preview of reopening a shop the closure <paramref name="Closure"/> closed.
/// </summary>
public sealed record PreviewReopeningCommand(AdminSessionCaller Caller, Guid Account, Guid Closure, Guid Shop)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(PreviewReopeningCommand);
}

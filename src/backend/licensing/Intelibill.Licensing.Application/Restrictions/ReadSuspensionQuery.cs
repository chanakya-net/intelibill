using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>
/// The account's recorded suspension <paramref name="Id"/>.
/// </summary>
public sealed record ReadSuspensionQuery(AdminSessionCaller Caller, Guid Account, Guid Id)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadSuspensionQuery);
}

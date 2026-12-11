using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>
/// Every recorded suspension of the account.
/// </summary>
public sealed record ListSuspensionsQuery(AdminSessionCaller Caller, Guid Account)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ListSuspensionsQuery);
}

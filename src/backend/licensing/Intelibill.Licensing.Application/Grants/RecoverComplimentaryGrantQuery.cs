using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Grants;

/// <summary>The caller's own complimentary grant recorded on the account under <paramref name="OperationKey"/>.</summary>
public sealed record RecoverComplimentaryGrantQuery(AdminSessionCaller Caller, Guid Account, Guid OperationKey)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RecoverComplimentaryGrantQuery);
}

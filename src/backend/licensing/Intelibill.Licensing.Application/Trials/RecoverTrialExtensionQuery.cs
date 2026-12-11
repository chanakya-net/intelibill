using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Trials;

/// <summary>
/// The caller's own trial extension recorded for the shop under <paramref name="OperationKey"/>.
/// </summary>
public sealed record RecoverTrialExtensionQuery(AdminSessionCaller Caller, Guid Account, Guid Shop, Guid OperationKey)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RecoverTrialExtensionQuery);
}

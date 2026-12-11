using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Status;

/// <summary>A provider's read of one account's closures.</summary>
public sealed record ReadAccountClosuresQuery(AdminSessionCaller Caller, Guid Account)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadAccountClosuresQuery);
}

using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Status;

/// <summary>A provider's read of one shop's subscription status.</summary>
public sealed record ReadShopStatusQuery(AdminSessionCaller Caller, Guid Account, Guid Shop)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadShopStatusQuery);
}

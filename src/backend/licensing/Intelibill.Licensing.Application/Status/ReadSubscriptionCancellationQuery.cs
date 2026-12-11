using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Status;

/// <summary>A provider's read of one term's saved cancellation, from the <paramref name="After"/> cursor.</summary>
public sealed record ReadSubscriptionCancellationQuery(AdminSessionCaller Caller, Guid Account, Guid Term, Guid? After)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadSubscriptionCancellationQuery);
}

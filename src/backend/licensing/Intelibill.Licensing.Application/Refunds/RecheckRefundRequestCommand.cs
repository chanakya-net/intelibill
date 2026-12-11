using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Refunds;

/// <summary>
/// Schedules a provider lookup of one refund request's attempt; <paramref name="Simulated"/> names the outcome the local
/// simulator answers with, and is null outside the simulator.
/// </summary>
public sealed record RecheckRefundRequestCommand(AdminSessionCaller Caller, Guid Account, Guid Request, string? Simulated)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RecheckRefundRequestCommand);
}

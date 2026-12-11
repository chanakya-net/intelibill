using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>
/// The coverage transfers the account <paramref name="Source"/> is the source of.
/// </summary>
public sealed record ListCoverageTransfersQuery(AdminSessionCaller Caller, Guid Source)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ListCoverageTransfersQuery);
}

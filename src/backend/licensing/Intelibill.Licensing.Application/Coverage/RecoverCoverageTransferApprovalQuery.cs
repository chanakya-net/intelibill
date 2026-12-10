using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>
/// The caller's own approval of the transfer <paramref name="Transfer"/> recorded under <paramref
/// name="OperationKey"/>.
/// </summary>
public sealed record RecoverCoverageTransferApprovalQuery(AdminSessionCaller Caller, Guid Source, Guid Transfer, Guid OperationKey)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RecoverCoverageTransferApprovalQuery);
}

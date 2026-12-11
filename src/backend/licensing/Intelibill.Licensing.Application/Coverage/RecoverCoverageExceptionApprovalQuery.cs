using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>
/// The caller's own approval of the exception <paramref name="ExceptionId"/> recorded under
/// <paramref name="OperationKey"/>.
/// </summary>
public sealed record RecoverCoverageExceptionApprovalQuery(AdminSessionCaller Caller, Guid Account, Guid ExceptionId, Guid OperationKey)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RecoverCoverageExceptionApprovalQuery);
}

using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>
/// The approval of a reviewed coverage transfer; <paramref name="Request"/> is null when the body was not readable
/// JSON.
/// </summary>
public sealed record ApproveCoverageTransferCommand(AdminSessionCaller Caller, Guid Source, Guid Transfer,
    TransferApprovalRequest? Request)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ApproveCoverageTransferCommand);
}

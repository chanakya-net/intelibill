using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>
/// A review of the coverage transfer <paramref name="Transfer"/> before approval.
/// </summary>
public sealed record PreviewCoverageTransferCommand(AdminSessionCaller Caller, Guid Source, Guid Transfer)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(PreviewCoverageTransferCommand);
}

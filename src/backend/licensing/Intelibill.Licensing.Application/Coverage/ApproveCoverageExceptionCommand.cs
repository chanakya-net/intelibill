using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>
/// The approval of a reviewed coverage-replacement exception; <paramref name="Request"/> is null when the body was
/// not readable JSON.
/// </summary>
public sealed record ApproveCoverageExceptionCommand(AdminSessionCaller Caller, Guid Account, Guid ExceptionId,
    ApproveCoverageReplacementRequestV1? Request)
{
    /// <summary>The caller's session and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ApproveCoverageExceptionCommand);
}

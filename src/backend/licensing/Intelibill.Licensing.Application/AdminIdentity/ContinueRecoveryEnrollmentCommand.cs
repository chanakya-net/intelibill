namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>A continued recovery enrollment as submitted: email, password and continuation key, each possibly absent.</summary>
public sealed record ContinueRecoveryEnrollmentCommand(string? Email, string? Password, string? ContinuationKey)
{
    /// <summary>The password and key are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ContinueRecoveryEnrollmentCommand);
}

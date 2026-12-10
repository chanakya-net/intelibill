namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>A recovery-code redemption as submitted: email, password, recovery code and continuation key, each possibly absent.</summary>
public sealed record RedeemRecoveryCodeCommand(string? Email, string? Password, string? RecoveryCode, string? ContinuationKey)
{
    /// <summary>The password, code and key are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RedeemRecoveryCodeCommand);
}

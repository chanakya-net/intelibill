namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>A reviewed-reset redemption as submitted: email, password and reset grant, each possibly absent.</summary>
public sealed record RedeemRecoveryResetCommand(string? Email, string? Password, string? ResetToken)
{
    /// <summary>The password and grant are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RedeemRecoveryResetCommand);
}

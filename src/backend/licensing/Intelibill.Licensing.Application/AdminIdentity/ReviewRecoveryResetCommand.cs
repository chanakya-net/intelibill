namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>A platform owner's reviewed reset of another administrator's MFA, with the submitted evidence.</summary>
public sealed record ReviewRecoveryResetCommand(AdminSessionCaller Caller, AdminRecoveryReview Review)
{
    /// <summary>The target address and evidence are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReviewRecoveryResetCommand);
}
